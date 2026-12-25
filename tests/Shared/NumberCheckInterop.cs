using Bunit;

namespace Honua.Console.TestSupport;

// Stands in for the browser that says which number inputs hold invalid text.
internal sealed class NumberCheckInterop
{
    private readonly JSRuntimeInvocationHandler<string[]> _fieldsToCorrect;
    private readonly JSRuntimeInvocationHandler<bool> _isEmptied;

    public NumberCheckInterop(BunitContext context)
    {
        var module = context.JSInterop.SetupModule("./_content/Honua.Console.Shell/input-validity.js");
        _fieldsToCorrect = module.Setup<string[]>("fieldsToCorrect", _ => true);
        _fieldsToCorrect.SetResult([]);
        _isEmptied = module.Setup<bool>("isEmptied", _ => true);
        _isEmptied.SetResult(true);
    }

    public void ReportInvalidText(params string[] names)
    {
        _isEmptied.SetResult(false);
        _fieldsToCorrect.SetResult(names);
    }
}
