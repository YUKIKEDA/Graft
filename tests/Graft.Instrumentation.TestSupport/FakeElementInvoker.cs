using Graft.Instrumentation.Actions;
using Graft.Instrumentation.Elements;

namespace Graft.TestSupport;

/// <summary>
/// Invoker that records the last automation id and can throw a resolve error.
/// </summary>
internal sealed class FakeElementInvoker : IElementInvoker
{
    private readonly string? _throwCode;

    public FakeElementInvoker(string? throwCode = null) => _throwCode = throwCode;

    public string? LastAutomationId { get; private set; }

    public string? LastName { get; private set; }

    public void Invoke(ElementSelector selector)
    {
        LastAutomationId = selector.AutomationId;
        LastName = selector.Name;
        if (_throwCode is not null)
        {
            throw new ElementResolveException(_throwCode, "fake failure");
        }
    }

    public void BeginInvoke(ElementSelector selector) => Invoke(selector);

    public void RightClick(ElementSelector selector) => Invoke(selector);

    public void DoubleClick(ElementSelector selector) => Invoke(selector);

    public void Hover(ElementSelector selector) => Invoke(selector);

    public void Drag(ElementSelector from, ElementSelector to) => Invoke(from);

    public void ClickAt(ElementSelector selector, double offsetX, double offsetY) => Invoke(selector);

    public void Wheel(ElementSelector selector, int delta) => Invoke(selector);

    public void MoveHuman(ElementSelector selector, HumanMouseMotion motion) => Invoke(selector);

    public void ClickHuman(ElementSelector selector, HumanMouseMotion motion, string button, int pressMs) => Invoke(selector);

    public void DoubleClickHuman(ElementSelector selector, HumanMouseMotion motion, int pressMs, int intervalMs) => Invoke(selector);

    public void DragHuman(ElementSelector from, ElementSelector to, HumanMouseMotion motion, int moveDurationMs, int holdMs) => Invoke(from);

    public void WheelHuman(ElementSelector selector, int delta, int steps, int intervalMs, int moveDurationMs) => Invoke(selector);
}
