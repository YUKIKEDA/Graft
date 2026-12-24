namespace Microsoft.Web.WebView2.Wpf;

/// <summary>
/// Test stub exposing <c>CallDevToolsProtocolMethodAsync(string, string)</c> for reflection bridge tests.
/// </summary>
internal sealed class FakeCoreWebView2
{
    public (string MethodName, string ParametersAsJson)? LastCall { get; private set; }

    public Task<string> CallDevToolsProtocolMethodAsync(string methodName, string parametersAsJson)
    {
        LastCall = (methodName, parametersAsJson);
        return Task.FromResult("""{"ok":true}""");
    }
}
