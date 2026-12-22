using System.Globalization;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

// Test-only. Opt in from tests; this is not the DI default.
public sealed class InMemoryConsoleSensorThingsClient : IConsoleSensorThingsClient
{
    private readonly IReadOnlyList<StaThing> _things;
    private readonly IReadOnlyList<StaDatastream> _datastreams;
    private readonly IReadOnlyDictionary<long, IReadOnlyList<StaObservation>> _observations;

    public InMemoryConsoleSensorThingsClient()
        : this(CreateSeed())
    {
    }

    public InMemoryConsoleSensorThingsClient(SensorThingsSeed seed)
    {
        ArgumentNullException.ThrowIfNull(seed);
        _things = seed.Things;
        _datastreams = seed.Datastreams;
        _observations = seed.Observations;
    }

    public Task<SensorThingsReadResult<StaEntitySet<StaThing>>> ListThingsAsync(
        int top = 50,
        int skip = 0,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(SensorThingsReadResult<StaEntitySet<StaThing>>.Ok(
            Page(_things, top, skip)));

    public Task<SensorThingsReadResult<StaEntitySet<StaDatastream>>> ListDatastreamsAsync(
        int top = 50,
        int skip = 0,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(SensorThingsReadResult<StaEntitySet<StaDatastream>>.Ok(
            Page(_datastreams, top, skip)));

    public Task<SensorThingsReadResult<StaDatastream>> GetDatastreamAsync(
        long datastreamId,
        bool expandObservations = false,
        int observationTop = 200,
        CancellationToken cancellationToken = default)
    {
        var datastream = _datastreams.FirstOrDefault(d => d.IotId == datastreamId);
        if (datastream is null)
        {
            return Task.FromResult(SensorThingsReadResult<StaDatastream>.Denied(
                SensorThingsReadStatus.Missing,
                $"Datastream({datastreamId.ToString(CultureInfo.InvariantCulture)}) not found."));
        }

        if (expandObservations)
        {
            datastream = datastream with
            {
                Observations = ObservationsFor(datastreamId).Take(observationTop).ToList()
            };
        }

        return Task.FromResult(SensorThingsReadResult<StaDatastream>.Ok(datastream));
    }

    public Task<SensorThingsReadResult<StaEntitySet<StaObservation>>> ListDatastreamObservationsAsync(
        long datastreamId,
        int top = 200,
        int skip = 0,
        CancellationToken cancellationToken = default)
    {
        if (_datastreams.All(d => d.IotId != datastreamId))
        {
            return Task.FromResult(SensorThingsReadResult<StaEntitySet<StaObservation>>.Denied(
                SensorThingsReadStatus.Missing,
                $"Datastream({datastreamId.ToString(CultureInfo.InvariantCulture)}) not found."));
        }

        return Task.FromResult(SensorThingsReadResult<StaEntitySet<StaObservation>>.Ok(
            Page(LatestFirst(datastreamId), top, skip)));
    }

    public Task<SensorThingsReadResult<SensorThingsTimeSeries>> GetDatastreamTimeSeriesAsync(
        long datastreamId,
        int top = 500,
        CancellationToken cancellationToken = default)
    {
        var datastream = _datastreams.FirstOrDefault(d => d.IotId == datastreamId);
        if (datastream is null)
        {
            return Task.FromResult(SensorThingsReadResult<SensorThingsTimeSeries>.Denied(
                SensorThingsReadStatus.Missing,
                $"Datastream({datastreamId.ToString(CultureInfo.InvariantCulture)}) not found."));
        }

        var loaded = LatestFirst(datastreamId).Take(top).ToList();
        var points = loaded
            .Where(o => o.NumericResult is not null)
            .Select(o => new SensorThingsTimeSeriesPoint(
                PhenomenonTimeOf(o),
                o.NumericResult!.Value))
            .OrderBy(p => p.PhenomenonTime)
            .ToList();

        return Task.FromResult(SensorThingsReadResult<SensorThingsTimeSeries>.Ok(
            new SensorThingsTimeSeries(
                datastreamId,
                datastream.Name,
                datastream.UnitOfMeasurement?.Symbol ?? string.Empty,
                points)
            {
                LoadedObservations = loaded.Count,
                TotalObservations = ObservationsFor(datastreamId).Count
            }));
    }

    private IReadOnlyList<StaObservation> ObservationsFor(long datastreamId) =>
        _observations.TryGetValue(datastreamId, out var observations) ? observations : [];

    private IReadOnlyList<StaObservation> LatestFirst(long datastreamId) =>
        ObservationsFor(datastreamId).OrderByDescending(PhenomenonTimeOf).ToList();

    private static DateTimeOffset PhenomenonTimeOf(StaObservation observation) =>
        DateTimeOffset.Parse(
            observation.PhenomenonTime,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    private static StaEntitySet<T> Page<T>(IReadOnlyList<T> source, int top, int skip)
    {
        var clampedSkip = Math.Max(0, skip);
        var clampedTop = Math.Clamp(top, 1, 1000);
        var value = source.Skip(clampedSkip).Take(clampedTop).ToList();
        return new StaEntitySet<T> { Value = value, Count = source.Count };
    }

    // Datastream id 1 matches the server's synthetic air-temperature seed so tests can assert that demo id.
    public static SensorThingsSeed CreateSeed()
    {
        var thing = new StaThing
        {
            IotId = 1,
            IotSelfLink = "https://example/sta/v1.1/Things(1)",
            Name = "Demo weather station",
            Description = "Synthetic SensorThings demo station.",
            DatastreamsNavigationLink = "https://example/sta/v1.1/Things(1)/Datastreams"
        };

        var datastream = new StaDatastream
        {
            IotId = 1,
            IotSelfLink = "https://example/sta/v1.1/Datastreams(1)",
            Name = "Air temperature",
            Description = "Hourly air-temperature observations.",
            ObservationType = "http://www.opengis.net/def/observationType/OGC-OM/2.0/OM_Measurement",
            UnitOfMeasurement = new StaUnitOfMeasurement
            {
                Name = "degree Celsius",
                Symbol = "°C",
                Definition = "http://unitsofmeasure.org/ucum.html#para-30"
            },
            PhenomenonTime = "2026-06-18T00:00:00Z/2026-06-19T23:00:00Z",
            ObservationsNavigationLink = "https://example/sta/v1.1/Datastreams(1)/Observations",
            ThingNavigationLink = "https://example/sta/v1.1/Datastreams(1)/Thing",
            Thing = thing
        };

        var observations = new List<StaObservation>(48);
        var start = new DateTimeOffset(2026, 6, 18, 0, 0, 0, TimeSpan.Zero);
        for (var hour = 0; hour < 48; hour++)
        {
            var time = start.AddHours(hour);
            var result = 15 + 8 * Math.Sin(hour / 24.0 * 2 * Math.PI);
            observations.Add(new StaObservation
            {
                IotId = hour + 1,
                IotSelfLink = $"https://example/sta/v1.1/Observations({(hour + 1).ToString(CultureInfo.InvariantCulture)})",
                PhenomenonTime = time.ToString("o", CultureInfo.InvariantCulture),
                Result = StaObservation.NumericResultValue(Math.Round(result, 2)),
                DatastreamNavigationLink = "https://example/sta/v1.1/Observations(1)/Datastream"
            });
        }

        return new SensorThingsSeed(
            [thing],
            [datastream],
            new Dictionary<long, IReadOnlyList<StaObservation>> { [1] = observations });
    }
}

public sealed record SensorThingsSeed(
    IReadOnlyList<StaThing> Things,
    IReadOnlyList<StaDatastream> Datastreams,
    IReadOnlyDictionary<long, IReadOnlyList<StaObservation>> Observations);
