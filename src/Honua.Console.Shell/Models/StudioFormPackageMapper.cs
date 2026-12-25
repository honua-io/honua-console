using System.Text.Json;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

public static class StudioFormPackageMapper
{
    private const string ProvenanceSource = "honua-console.studio.form-builder";

    // Options for the content-signature serialization. Only ever compared to another signature built
    // the same way, so the exact format is irrelevant — it just needs to be stable for equal content.
    private static readonly JsonSerializerOptions SignatureOptions = new(JsonSerializerDefaults.Web);

    public static StudioFormEditorState CreateTemplate()
    {
        var state = new StudioFormEditorState
        {
            Title = "Field inspection form",
            Description = "Authored in Honua Studio.",
            OfflineEnabled = true
        };

        state.Fields.Add(new StudioFormFieldEditor
        {
            FieldId = "asset_id",
            Label = "Asset ID",
            Group = "Identification",
            Type = "text",
            TargetField = "asset_id",
            Required = true
        });

        state.Fields.Add(new StudioFormFieldEditor
        {
            FieldId = "condition",
            Label = "Condition",
            Group = "Inspection",
            Type = "choice",
            TargetField = "condition",
            Required = true,
            DomainKind = "coded",
            Choices = "good=Good\nneeds-repair=Needs repair\ncritical=Critical"
        });

        return state;
    }

    public static HonuaFormPackageDocument ToDocument(StudioFormEditorState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        // Merge the modeled authoring fields onto the document this state was loaded from, so server-owned
        // fields the builder does not model survive a load → edit → save round-trip rather than being
        // dropped: the record `with` updates carry SchemaVersion, Metadata, the attachment byte limits,
        // SubmitPolicy.MaxOfflineAgeSeconds, OfflinePolicy.PreferredTransports, and (via the field/section
        // merges) per-field hints/defaults/read-only, the server-assigned section ids and descriptions, and
        // extra validation rules. A never-loaded draft has no baseline, so it builds from a fresh contract
        // document.
        // The absence of a loaded baseline — not a null provenance value — is what marks a brand-new
        // draft for the Console provenance stamp below.
        var isNewDraft = state.OriginalDocument is null;
        var baseDocument = state.OriginalDocument ?? new HonuaFormPackageDocument();

        var sections = new StudioFormSectionLayout(state);
        var fields = state.Fields.Select(field => ToFieldDefinition(field, state.Fields, sections)).ToArray();

        return baseDocument with
        {
            FormId = string.IsNullOrWhiteSpace(state.FormId) ? null : state.FormId,
            Title = NullIfBlank(state.Title),
            Description = NullIfBlank(state.Description),
            Target = (baseDocument.Target ?? new HonuaFormTargetDefinition()) with
            {
                ServiceId = NullIfBlank(state.ServiceId),
                LayerId = state.LayerId
            },
            Sections = sections.BuildSections(),
            Fields = fields,
            SubmitPolicy = baseDocument.SubmitPolicy with
            {
                AllowedOperations = BuildOperations(state),
                RequiresGeometry = state.RequiresGeometry,
                AllowAttachments = state.AllowAttachments
            },
            AttachmentPolicy = baseDocument.AttachmentPolicy with
            {
                Enabled = state.AttachmentsEnabled,
                MaxAttachmentsPerSubmission = state.MaxAttachmentsPerSubmission,
                AllowedContentTypes = SplitList(state.AllowedContentTypes),
                Fields = state.Fields
                    .Select(ToAttachmentPolicy)
                    .OfType<HonuaFormFieldAttachmentPolicy>()
                    .DistinctBy(policy => policy.FieldId, StringComparer.OrdinalIgnoreCase)
                    .ToArray(),
                RequireExifStripping = state.RequireExifStripping,
                RequireFaceBlur = state.RequireFaceBlur,
                RequireRedaction = state.RequireRedaction
            },
            PrivacyPolicy = baseDocument.PrivacyPolicy with
            {
                PrivateFieldIds = state.Fields
                    .Select(PrivateListEntryOf)
                    .OfType<string>()
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray(),
                RequiredTransformations = SplitList(state.RequiredTransformations),
                CaptureActor = state.CaptureActor,
                CaptureDeviceId = state.CaptureDeviceId,
                RetentionDays = state.PrivacyRetentionDays
            },
            OfflinePolicy = baseDocument.OfflinePolicy with
            {
                Enabled = state.OfflineEnabled,
                ReplicaTransportEnabled = state.ReplicaTransportEnabled,
                FieldCollectionTransportEnabled = state.FieldCollectionTransportEnabled,
                ConflictReviewMode = NullIfBlank(state.ConflictReviewMode) ?? "defer"
            },
            // Stamp Console provenance only when authoring a brand-new draft. An existing server-owned
            // package keeps exactly the provenance the server recorded — including none — so loading a
            // package the server never attributed to Console is not silently relabeled as Console-authored
            // on save (the builder does not model provenance).
            Provenance = isNewDraft
                ? new HonuaFormProvenanceRef
                {
                    Source = ProvenanceSource,
                    SourceVersion = "1"
                }
                : baseDocument.Provenance,
            Metadata = FormBuilderMetadataCodec.MergeFieldUiMetadata(baseDocument, state.Fields, fields)
        };
    }

    public static StudioFormEditorState ToEditorState(HonuaFormPackageVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);

        // The wire document and its nested policies/collections declare non-null initializers, but
        // System.Text.Json overrides those with null when the server emits an explicit JSON null for the key
        // (an omitted key keeps the initializer), so coalesce every nested object/collection before deref.
        var document = StudioFormSectionLayout.WithDistinctSectionIds(version.Package ?? new HonuaFormPackageDocument());
        var privacyPolicy = document.PrivacyPolicy ?? new HonuaFormPrivacyPolicy();
        var attachmentPolicy = document.AttachmentPolicy ?? new HonuaFormAttachmentPolicy();
        var submitPolicy = document.SubmitPolicy ?? new HonuaFormSubmitPolicy();
        var offlinePolicy = document.OfflinePolicy ?? new HonuaFormOfflinePolicy();
        var privateIds = new HashSet<string>(
            (privacyPolicy.PrivateFieldIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id)),
            StringComparer.OrdinalIgnoreCase);

        var state = new StudioFormEditorState
        {
            FormId = version.FormId,
            Version = version.Version,
            Status = version.Status,
            ETag = version.ETag,
            ReopenedFromVersion = version.ReopenedFromVersion,
            Title = document.Title ?? string.Empty,
            Description = document.Description ?? string.Empty,
            ServiceId = document.Target?.ServiceId ?? string.Empty,
            LayerId = document.Target?.LayerId ?? 0,
            AllowCreate = HasOperation(submitPolicy, HonuaFormSubmissionOperations.Create),
            AllowUpdate = HasOperation(submitPolicy, HonuaFormSubmissionOperations.Update),
            AllowDelete = HasOperation(submitPolicy, HonuaFormSubmissionOperations.Delete),
            RequiresGeometry = submitPolicy.RequiresGeometry,
            AllowAttachments = submitPolicy.AllowAttachments,
            AttachmentsEnabled = attachmentPolicy.Enabled,
            MaxAttachmentsPerSubmission = attachmentPolicy.MaxAttachmentsPerSubmission,
            AllowedContentTypes = JoinList(attachmentPolicy.AllowedContentTypes),
            RequireExifStripping = attachmentPolicy.RequireExifStripping,
            RequireFaceBlur = attachmentPolicy.RequireFaceBlur,
            RequireRedaction = attachmentPolicy.RequireRedaction,
            PrivacyRetentionDays = privacyPolicy.RetentionDays,
            CaptureActor = privacyPolicy.CaptureActor,
            CaptureDeviceId = privacyPolicy.CaptureDeviceId,
            RequiredTransformations = JoinList(privacyPolicy.RequiredTransformations),
            OfflineEnabled = offlinePolicy.Enabled,
            ReplicaTransportEnabled = offlinePolicy.ReplicaTransportEnabled,
            FieldCollectionTransportEnabled = offlinePolicy.FieldCollectionTransportEnabled,
            ConflictReviewMode = offlinePolicy.ConflictReviewMode ?? "defer",
            LastValidation = ToValidationView(version.Validation)
        };

        FormBuilderMetadataCodec.HydrateSectionDescriptions(document.Sections, state.SectionDescriptions);
        foreach (var field in document.Fields)
        {
            var privateListEntry = field.FieldId is not null && privateIds.TryGetValue(field.FieldId, out var entry) ? entry : null;
            state.Fields.Add(ToFieldEditor(new StudioFormLoadedField(field, AttachmentPolicyFor(field, document), privateListEntry), document.Sections));
        }
        FormBuilderMetadataCodec.HydrateFieldUiMetadata(document.Metadata, state.Fields);

        // Keep the loaded server document so a later ToDocument merges modeled edits onto it instead of
        // dropping server-owned fields the authoring UI never models. Set before the signature is computed
        // so the dirty baseline reflects the same merged document a save would send.
        state.OriginalDocument = document;

        // Capture the baseline content signature so later local edits register as unsaved (dirty).
        state.SavedSignature = ComputeContentSignature(state);
        return state;
    }

    public static string ComputeContentSignature(StudioFormEditorState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Serialize(ToDocument(state), SignatureOptions);
    }

    // The document as the builder sends it back unedited, so that omitted and default values compare as equal.
    public static HonuaFormPackageDocument AsLoaded(HonuaFormPackageDocument document) =>
        ToDocument(ToEditorState(new HonuaFormPackageVersion { FormId = document.FormId ?? string.Empty, Package = document }));

    public static bool HasUnsavedEdits(StudioFormEditorState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return !string.Equals(ComputeContentSignature(state), state.SavedSignature, StringComparison.Ordinal);
    }

    public static StudioFormValidationView? ToValidationView(HonuaFormPackageValidationResult? result)
    {
        if (result is null)
        {
            return null;
        }

        var issues = (result.Issues ?? [])
            .Select(issue => new StudioFormValidationItem(
                string.IsNullOrWhiteSpace(issue.Severity) ? "error" : issue.Severity,
                issue.Code,
                issue.FieldId,
                issue.Message))
            .ToArray();

        return new StudioFormValidationView(result.IsValid, issues);
    }

    public static StudioFormPackageListItem ToListItem(HonuaFormPackageSummary summary) =>
        new(
            summary.FormId,
            string.IsNullOrWhiteSpace(summary.Title) ? summary.FormId : summary.Title,
            summary.ServiceId,
            summary.LayerId,
            summary.CurrentDraftVersion,
            summary.CurrentPublishedVersion,
            summary.UpdatedAt);

    private static HonuaFormFieldDefinition ToFieldDefinition(
        StudioFormFieldEditor field,
        IReadOnlyList<StudioFormFieldEditor> allFields,
        StudioFormSectionLayout sections)
    {
        var loadedField = field.Loaded;
        var original = loadedField?.Definition;
        var loaded = loadedField is null ? new StudioFormFieldEditor() : ToFieldEditor(loadedField);
        var keepsValueKind = StudioFormFieldTypes.ValueKindOf(field.Type) == StudioFormFieldTypes.ValueKindOf(loaded.Type);
        var domain = original is not null && DomainOf(field) == DomainOf(loaded)
            ? original.Domain
            : ToDomain(field, field.DomainKind == loaded.DomainKind ? original?.Domain : null);

        // Merge onto the original field so that what the builder does not show survives. SectionId resolves through
        // the same shared lookup the sections use, so the field references the section's preserved server id.
        return (original ?? new HonuaFormFieldDefinition()) with
        {
            FieldId = NullIfBlank(field.FieldId),
            Label = NullIfBlank(field.Label),
            Hint = NullIfBlank(field.Hint),
            Type = NullIfBlank(field.Type) ?? "text",
            TargetField = field.IsAttachment && !loaded.IsAttachment ? null : NullIfBlank(field.TargetField),
            SectionId = sections.SavedIdFor(field),
            Required = field.Required,
            ReadOnly = field.ReadOnly,
            Private = loadedField is not null && field.Private == loadedField.IsPrivate ? loadedField.Definition.Private : field.Private,
            DefaultValue = original is not null && keepsValueKind && field.DefaultValue == loaded.DefaultValue
                ? original.DefaultValue
                : ToDefaultValue(field, keepsValueKind ? original?.DefaultValue : null),
            // The builder cannot show every rule the server stores, so one that was not edited is sent back as it came.
            Domain = keepsValueKind ? domain : WithCodesOfType(domain, field.Type),
            Validation = original is not null && ValidationOf(field) == ValidationOf(loaded)
                ? original.Validation ?? []
                : ToValidationRules(field, original?.Validation ?? []),
            Visibility = original is not null && VisibilityOf(field) == VisibilityOf(loaded)
                ? original.Visibility
                : ToVisibility(field, allFields, original?.Visibility)
        };
    }

    private static JsonElement? ToDefaultValue(StudioFormFieldEditor field, JsonElement? original) =>
        string.IsNullOrWhiteSpace(field.DefaultValue) ? null : ParseTypedValue(field.Type, field.DefaultValue, original);

    private static HonuaFormFieldDomainDefinition? WithCodesOfType(HonuaFormFieldDomainDefinition? domain, string fieldType) =>
        domain is null || StudioFormFieldTypes.ValueKindOf(fieldType) == StudioFormValueKind.Unspecified
            ? domain
            : domain with
            {
                Choices = (domain.Choices ?? [])
                    .Select(choice => choice with { Code = StudioFormFieldValue.ParseOrText(fieldType, JsonElementToString(choice.Code)) })
                    .ToArray()
            };

    private static (string, string, string, string) DomainOf(StudioFormFieldEditor field) =>
        (field.DomainKind, field.Choices, field.RangeMin, field.RangeMax);

    private static (string, string, string) ValidationOf(StudioFormFieldEditor field) =>
        (field.ValidationType, field.ValidationValue, field.ValidationMessage);

    private static (string, string, string) VisibilityOf(StudioFormFieldEditor field) =>
        (field.VisibilityDependsOn, field.VisibilityOperator, field.VisibilityValue);

    private static StudioFormFieldEditor ToFieldEditor(
        StudioFormLoadedField loaded,
        IReadOnlyList<HonuaFormSectionDefinition> sections)
    {
        var editor = ToFieldEditor(loaded);
        editor.OriginalSectionId = StudioFormSectionLayout.SectionIdOf(loaded.Definition, sections) ?? string.Empty;
        editor.Group = StudioFormSectionLayout.LabelFor(editor.OriginalSectionId, sections);
        return editor;
    }

    private static StudioFormFieldEditor ToFieldEditor(StudioFormLoadedField loaded)
    {
        var field = loaded.Definition;
        var editor = new StudioFormFieldEditor
        {
            Loaded = loaded,
            FieldId = field.FieldId ?? string.Empty,
            Label = field.Label ?? string.Empty,
            Hint = field.Hint ?? string.Empty,
            Type = field.Type ?? "text",
            TargetField = field.TargetField ?? string.Empty,
            Required = field.Required,
            ReadOnly = field.ReadOnly,
            Private = loaded.IsPrivate,
            AttachmentMaxCount = loaded.AttachmentPolicy?.MaxCount,
            DefaultValue = field.DefaultValue is { } defaultValue ? JsonElementToString(defaultValue) : string.Empty
        };

        if (field.Domain is { } domain)
        {
            var choices = domain.Choices ?? [];
            if (choices.Length > 0)
            {
                editor.DomainKind = "coded";
                editor.Choices = string.Join(
                    '\n',
                    choices.Select(ToChoiceEditorLine));
            }
            else if (domain.Min is not null || domain.Max is not null)
            {
                editor.DomainKind = "range";
                editor.RangeMin = domain.Min is { } min ? JsonElementToString(min) : string.Empty;
                editor.RangeMax = domain.Max is { } max ? JsonElementToString(max) : string.Empty;
            }
        }

        if ((field.Validation ?? []).FirstOrDefault() is { } rule && !string.IsNullOrWhiteSpace(rule.Type))
        {
            editor.ValidationType = rule.Type!;
            editor.ValidationMessage = rule.Message ?? string.Empty;
            editor.ValidationValue = ExtractRuleValue(rule.Parameters);
        }

        if (field.Visibility is { } visibility && !string.IsNullOrWhiteSpace(visibility.DependsOnFieldId))
        {
            editor.VisibilityDependsOn = visibility.DependsOnFieldId!;
            editor.VisibilityOperator = NullIfBlank(visibility.Operator) ?? "equals";
            editor.VisibilityValue = visibility.Value is { } value ? JsonElementToString(value) : string.Empty;
        }

        return editor;
    }

    private static HonuaFormFieldDomainDefinition? ToDomain(
        StudioFormFieldEditor field,
        HonuaFormFieldDomainDefinition? original)
    {
        if (string.Equals(field.DomainKind, "coded", StringComparison.OrdinalIgnoreCase))
        {
            var choices = ParseChoices(field, original?.Choices ?? []);
            return choices.Length == 0
                ? null
                : (original ?? new HonuaFormFieldDomainDefinition()) with { Type = original?.Type ?? "codedValue", Choices = choices };
        }

        if (string.Equals(field.DomainKind, "range", StringComparison.OrdinalIgnoreCase))
        {
            var min = ParseNumberElement(field.RangeMin, original?.Min);
            var max = ParseNumberElement(field.RangeMax, original?.Max);
            if (min is null && max is null)
            {
                return null;
            }

            return (original ?? new HonuaFormFieldDomainDefinition()) with { Type = original?.Type ?? "range", Min = min, Max = max };
        }

        return null;
    }

    private static HonuaFormValidationRule[] ToValidationRules(
        StudioFormFieldEditor field,
        IReadOnlyList<HonuaFormValidationRule> originalRules)
    {
        // The editor hydrates a single rule from the server's first rule (ToFieldEditor reads
        // Validation.FirstOrDefault), so it owns rule[0]; preserve any further server rules it never
        // modeled rather than dropping them on save.
        var originalFirst = originalRules.FirstOrDefault();
        var preserved = originalRules.Skip(1).ToArray();

        if (string.IsNullOrWhiteSpace(field.ValidationType)
            || string.Equals(field.ValidationType, "none", StringComparison.OrdinalIgnoreCase))
        {
            return preserved;
        }

        var validationType = field.ValidationType.Trim();
        if (!IsSupportedValidationType(validationType))
        {
            return originalFirst is not null
                && string.Equals(validationType, originalFirst.Type, StringComparison.Ordinal)
                ? [originalFirst, .. preserved]
                : preserved;
        }

        if (originalFirst is not null && IsValidationRuleUnchanged(field, originalFirst))
        {
            return originalRules.ToArray();
        }

        if (originalFirst is not null
            && string.Equals(validationType, originalFirst.Type, StringComparison.Ordinal)
            && !IsSupportedValidationRule(originalFirst))
        {
            return [originalFirst, .. preserved];
        }

        var sameSupportedOriginal = originalFirst is not null
            && string.Equals(validationType, originalFirst.Type, StringComparison.Ordinal)
            && IsSupportedValidationRule(originalFirst);
        var numeric = validationType is "minLength" or "maxLength" or "min" or "max";
        JsonElement? parameters = validationType switch
        {
            "regex" => MergeValidationParameter(
                sameSupportedOriginal ? originalFirst?.Parameters : null,
                "pattern",
                string.IsNullOrWhiteSpace(field.ValidationValue)
                    ? null
                    : JsonSerializer.SerializeToElement(field.ValidationValue)),
            _ when numeric => MergeValidationParameter(
                sameSupportedOriginal ? originalFirst?.Parameters : null,
                "value",
                ParseNumberElement(
                    field.ValidationValue,
                    sameSupportedOriginal ? GetModeledParameter(originalFirst?.Parameters, "value") : null)),
            _ => null
        };

        return
        [
            (originalFirst ?? new HonuaFormValidationRule()) with
            {
                RuleId = sameSupportedOriginal && !string.IsNullOrWhiteSpace(originalFirst!.RuleId)
                    ? originalFirst.RuleId
                    : $"{field.FieldId}-{validationType}",
                Type = validationType,
                Message = NullIfBlank(field.ValidationMessage),
                Parameters = parameters
            },
            .. preserved
        ];
    }

    private static HonuaFormConditionalRule? ToVisibility(
        StudioFormFieldEditor field,
        IReadOnlyList<StudioFormFieldEditor> allFields,
        HonuaFormConditionalRule? original)
    {
        if (string.IsNullOrWhiteSpace(field.VisibilityDependsOn))
        {
            return null;
        }

        var op = NullIfBlank(field.VisibilityOperator) ?? "equals";
        var needsValue = op is not ("isEmpty" or "isNotEmpty");
        var comparedType = op is "in" or "contains"
            ? null
            : allFields.FirstOrDefault(other => IsSameId(other.FieldId?.Trim(), field.VisibilityDependsOn.Trim()))?.Type;
        return (original ?? new HonuaFormConditionalRule()) with
        {
            DependsOnFieldId = field.VisibilityDependsOn.Trim(),
            Operator = op,
            Value = needsValue && !string.IsNullOrWhiteSpace(field.VisibilityValue)
                ? ParseTypedValue(comparedType, field.VisibilityValue, original?.Value)
                : null
        };
    }

    // Fields can share an id in a draft; the policy is then meant for those that take attachments.
    private static HonuaFormFieldAttachmentPolicy? AttachmentPolicyFor(HonuaFormFieldDefinition field, HonuaFormPackageDocument document)
    {
        var takesAttachments = TakesAttachments(field);
        return document.Fields.Any(other => IsSameId(other.FieldId, field.FieldId) && TakesAttachments(other) && !takesAttachments)
            ? null
            : (document.AttachmentPolicy?.Fields ?? []).FirstOrDefault(policy => IsSameId(policy.FieldId, field.FieldId));
    }

    private static bool TakesAttachments(HonuaFormFieldDefinition field) => StudioFormFieldTypes.TakesAttachments(field.Type);

    internal static bool IsSameId(string? left, string? right) =>
        !string.IsNullOrWhiteSpace(left) && string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static string? PrivateListEntryOf(StudioFormFieldEditor field)
    {
        var wasEdited = field.Loaded is null || field.Private != field.Loaded.IsPrivate;
        var savedEntry = field.Loaded?.PrivateListEntry;
        if (!field.Private || (!wasEdited && savedEntry is null))
        {
            return null;
        }

        return IsSameId(savedEntry, field.FieldId) ? savedEntry : NullIfBlank(field.FieldId);
    }

    private static HonuaFormFieldAttachmentPolicy? ToAttachmentPolicy(StudioFormFieldEditor field)
    {
        if (NullIfBlank(field.FieldId) is not { } editedId)
        {
            return null;
        }

        var saved = field.Loaded?.AttachmentPolicy;
        var loaded = field.Loaded is null ? null : ToFieldEditor(field.Loaded);
        var fieldId = IsSameId(saved?.FieldId, editedId) ? saved!.FieldId : editedId;
        // The server has attachment types the builder does not know, so only a changed type drops the policy.
        if (!field.IsAttachment && (saved is null || loaded?.Type != field.Type))
        {
            return null;
        }

        var requiredWasEdited = loaded is null || loaded.IsAttachment != field.IsAttachment || loaded.Required != field.Required;
        if (saved is null && !requiredWasEdited && field.AttachmentMaxCount is null)
        {
            return null;
        }

        return (saved ?? new HonuaFormFieldAttachmentPolicy()) with
        {
            FieldId = fieldId,
            Required = saved is null || requiredWasEdited ? field.Required : saved.Required,
            MaxCount = field.AttachmentMaxCount
        };
    }

    private static string[] BuildOperations(StudioFormEditorState state)
    {
        var operations = new List<string>();
        if (state.AllowCreate)
        {
            operations.Add(HonuaFormSubmissionOperations.Create);
        }

        if (state.AllowUpdate)
        {
            operations.Add(HonuaFormSubmissionOperations.Update);
        }

        if (state.AllowDelete)
        {
            operations.Add(HonuaFormSubmissionOperations.Delete);
        }

        // Persist exactly what the operator selected. Never silently fabricate a `create` when every
        // operation is unchecked — that would save a write the editor does not show. A form with no submit
        // operation is instead blocked at the pre-publish gate (StudioFormPublishEvaluator), so the empty
        // selection surfaces as an explicit, fixable requirement rather than a hidden default.
        return operations.ToArray();
    }

    private static HonuaFormDomainChoice[] ParseChoices(
        StudioFormFieldEditor field,
        IReadOnlyList<HonuaFormDomainChoice> originalChoices)
    {
        var raw = field.Choices;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        var originalByEditorLine = originalChoices
            .Select(choice => new { Line = ToChoiceEditorLine(choice), Choice = choice })
            .GroupBy(item => item.Line, StringComparer.Ordinal)
            .Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.First().Choice, StringComparer.Ordinal);

        var originalByCode = originalChoices
            .GroupBy(choice => JsonElementToString(choice.Code), StringComparer.Ordinal)
            .Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        // Known server codes, longest first. A coded value is an arbitrary JSON value, so a string code can
        // itself contain '=' (valid server content). The editor encodes choices as "code=label" lines, so
        // match a whole known code before falling back to splitting on the first '=' — otherwise an
        // untouched choice whose code embeds '=' would be truncated and its remainder bled into the label
        // on save.
        var knownCodes = originalByCode.Keys
            .OrderByDescending(value => value.Length)
            .ToArray();

        return raw
            .Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
            .Select((line, index) =>
            {
                if (index < originalChoices.Count
                    && string.Equals(line, ToChoiceEditorLine(originalChoices[index]), StringComparison.Ordinal))
                {
                    return originalChoices[index];
                }

                if (originalByEditorLine.TryGetValue(line, out var originalChoice))
                {
                    return originalChoice;
                }

                var (code, label) = SplitChoiceLine(line, knownCodes);
                return originalByCode.TryGetValue(code, out var relabelled)
                    ? relabelled with { Label = label }
                    : new HonuaFormDomainChoice { Code = StudioFormFieldValue.ParseOrText(field.Type, code), Label = label };
            })
            .ToArray();
    }

    private static string ToChoiceEditorLine(HonuaFormDomainChoice choice)
    {
        var code = JsonElementToString(choice.Code);
        return string.IsNullOrWhiteSpace(choice.Label) ? code : $"{code}={choice.Label}";
    }

    // Recover the (code, label) that a new or edited "code=label" line was built from. Unchanged server
    // lines are preserved by position before this fallback. A known server code is matched whole (longest
    // first, so a code that is a prefix of another still wins its own line), which lets a code containing
    // '=' survive intact; a line the operator typed that matches no known code splits on the first '='.
    // A line that is exactly a known code defaults the label to the code.
    private static (string Code, string Label) SplitChoiceLine(string line, string[] knownCodes)
    {
        foreach (var code in knownCodes)
        {
            if (string.Equals(line, code, StringComparison.Ordinal))
            {
                return (code, code);
            }

            if (line.Length > code.Length
                && line[code.Length] == '='
                && line.StartsWith(code, StringComparison.Ordinal))
            {
                return (code, line[(code.Length + 1)..]);
            }
        }

        var separator = line.IndexOf('=', StringComparison.Ordinal);
        return separator > 0
            ? (line[..separator], line[(separator + 1)..])
            : (line, line);
    }

    private static JsonElement ParseTypedValue(string? fieldType, string raw, JsonElement? original) =>
        StudioFormFieldTypes.ValueKindOf(fieldType) is StudioFormValueKind.Integer or StudioFormValueKind.Number or StudioFormValueKind.Boolean or StudioFormValueKind.Json
            && StudioFormFieldValue.Parse(fieldType, raw) is { } typed
            ? typed
            : ParseValueElement(raw, original);

    private static JsonElement ParseValueElement(string raw, JsonElement? original)
    {
        if (original is not { } originalValue)
        {
            return JsonSerializer.SerializeToElement(raw);
        }

        if (string.Equals(raw, JsonElementToString(originalValue), StringComparison.Ordinal))
        {
            return originalValue;
        }

        return originalValue.ValueKind switch
        {
            JsonValueKind.Number when TryParseJsonElement(raw, out var parsed) && parsed.ValueKind == JsonValueKind.Number => parsed,
            JsonValueKind.True or JsonValueKind.False when bool.TryParse(raw, out var parsedBool) => JsonSerializer.SerializeToElement(parsedBool),
            JsonValueKind.Array when TryParseJsonElement(raw, out var parsed) && parsed.ValueKind == JsonValueKind.Array => parsed,
            JsonValueKind.Object when TryParseJsonElement(raw, out var parsed) && parsed.ValueKind == JsonValueKind.Object => parsed,
            JsonValueKind.Null when string.Equals(raw, "null", StringComparison.OrdinalIgnoreCase) => JsonSerializer.SerializeToElement<string?>(null),
            _ => JsonSerializer.SerializeToElement(raw)
        };
    }

    private static bool TryParseJsonElement(string raw, out JsonElement element)
    {
        try
        {
            using var document = JsonDocument.Parse(raw);
            element = document.RootElement.Clone();
            return true;
        }
        catch (JsonException)
        {
            element = default;
            return false;
        }
    }

    private static bool HasOperation(HonuaFormSubmitPolicy policy, string operation) =>
        (policy.AllowedOperations ?? []).Any(value => string.Equals(value, operation, StringComparison.OrdinalIgnoreCase));

    private static string ExtractRuleValue(JsonElement? parameters)
    {
        if (parameters is not { } element || element.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        if (element.TryGetProperty("pattern", out var pattern) && pattern.ValueKind == JsonValueKind.String)
        {
            return pattern.GetString() ?? string.Empty;
        }

        if (element.TryGetProperty("value", out var value))
        {
            return JsonElementToString(value);
        }

        return string.Empty;
    }

    private static bool IsValidationRuleUnchanged(StudioFormFieldEditor field, HonuaFormValidationRule original) =>
        string.Equals(field.ValidationType.Trim(), original.Type, StringComparison.Ordinal)
        && string.Equals(NullIfBlank(field.ValidationMessage), NullIfBlank(original.Message), StringComparison.Ordinal)
        && string.Equals(field.ValidationValue, ExtractRuleValue(original.Parameters), StringComparison.Ordinal);

    private static bool IsSupportedValidationType(string? type) =>
        type is "regex" or "minLength" or "maxLength" or "min" or "max";

    private static bool IsSupportedValidationRule(HonuaFormValidationRule rule)
    {
        var type = NullIfBlank(rule.Type);
        if (!IsSupportedValidationType(type))
        {
            return false;
        }

        if (type == "regex")
        {
            return rule.Parameters is null
                || rule.Parameters.Value.ValueKind == JsonValueKind.Null
                || rule.Parameters.Value.ValueKind == JsonValueKind.Undefined
                || (rule.Parameters.Value.ValueKind == JsonValueKind.Object
                    && rule.Parameters.Value.TryGetProperty("pattern", out var pattern)
                    && pattern.ValueKind == JsonValueKind.String);
        }

        return HasModeledParameter(rule.Parameters, "value");
    }

    private static bool HasModeledParameter(JsonElement? parameters, string propertyName) =>
        parameters is null
        || parameters.Value.ValueKind == JsonValueKind.Null
        || parameters.Value.ValueKind == JsonValueKind.Undefined
        || (parameters.Value.ValueKind == JsonValueKind.Object
            && parameters.Value.TryGetProperty(propertyName, out _));

    private static JsonElement? MergeValidationParameter(
        JsonElement? originalParameters,
        string propertyName,
        JsonElement? value)
    {
        var properties = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (originalParameters is { } original && original.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in original.EnumerateObject())
            {
                properties[property.Name] = property.Value.Clone();
            }
        }

        if (value is { } modeledValue)
        {
            properties[propertyName] = modeledValue;
        }
        else
        {
            properties.Remove(propertyName);
        }

        return properties.Count == 0 ? null : JsonSerializer.SerializeToElement(properties);
    }

    private static JsonElement? GetModeledParameter(JsonElement? parameters, string propertyName) =>
        parameters is { ValueKind: JsonValueKind.Object } element
            && element.TryGetProperty(propertyName, out var property)
            ? property
            : null;

    private static JsonElement? ParseNumberElement(string raw, JsonElement? original = null)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (original is { } originalValue
            && string.Equals(trimmed, JsonElementToString(originalValue), StringComparison.Ordinal))
        {
            return originalValue;
        }

        try
        {
            using var document = JsonDocument.Parse(trimmed);
            return document.RootElement.ValueKind == JsonValueKind.Number
                ? document.RootElement.Clone()
                : JsonSerializer.SerializeToElement(trimmed);
        }
        catch (JsonException)
        {
            return JsonSerializer.SerializeToElement(trimmed);
        }
    }

    private static string JsonElementToString(JsonElement element) =>
        element.ValueKind switch
        {
            JsonValueKind.String => element.GetString() ?? string.Empty,
            JsonValueKind.Null or JsonValueKind.Undefined => string.Empty,
            _ => element.GetRawText()
        };

    private static string[] SplitList(string raw) =>
        string.IsNullOrWhiteSpace(raw)
            ? []
            : raw
                .Split([',', '\n', '\r', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

    private static string JoinList(IReadOnlyList<string>? values) =>
        values is null || values.Count == 0 ? string.Empty : string.Join(", ", values);

    internal static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
