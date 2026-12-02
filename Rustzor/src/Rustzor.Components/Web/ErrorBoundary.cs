using Microsoft.AspNetCore.Components.Rendering;

namespace Microsoft.AspNetCore.Components.Web;

/// <summary>Catches the exceptions of the components inside it: from rendering, the lifecycle and event handlers.</summary>
public abstract class ErrorBoundaryBase : ComponentBase
{
    private int _errorCount;

    [Parameter] public RenderFragment? ChildContent { get; set; }
    [Parameter] public RenderFragment<Exception>? ErrorContent { get; set; }

    /// <summary>How many errors to take before giving up: one that returns after every <see cref="Recover"/> would not end.</summary>
    [Parameter] public int MaximumErrorCount { get; set; } = 100;

    protected Exception? CurrentException { get; private set; }

    /// <summary>Shows the content again.</summary>
    public void Recover()
    {
        if (CurrentException is null) return;
        _errorCount = 0;
        CurrentException = null;
        StateHasChanged();
    }

    protected abstract Task OnErrorAsync(Exception exception);

    /// <summary>False when this is already showing an error, so it came from the error content.</summary>
    internal bool TryHandle(Exception exception)
    {
        if (CurrentException is not null || ++_errorCount > MaximumErrorCount) return false;
        CurrentException = exception;
        _ = OnErrorAsync(exception);
        StateHasChanged();
        return true;
    }
}

/// <summary>Shows <see cref="ErrorBoundaryBase.ErrorContent"/> instead of its content after an exception, and logs it.</summary>
public class ErrorBoundary : ErrorBoundaryBase
{
    protected override Task OnErrorAsync(Exception exception)
    {
        Rustzor.Interop.Js.Log(2, "Caught by an error boundary: " + exception.GetType().Name + ": " + exception.Message);
        return Task.CompletedTask;
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (CurrentException is null)
        {
            builder.AddContent(0, ChildContent);
            return;
        }
        if (ErrorContent is not null)
        {
            builder.AddContent(1, ErrorContent(CurrentException));
            return;
        }
        builder.OpenElement(2, "div");
        builder.AddAttribute(3, "class", "blazor-error-boundary rz-error-boundary");
        builder.AddContent(4, "An error has occurred.");
        builder.CloseElement();
    }
}
