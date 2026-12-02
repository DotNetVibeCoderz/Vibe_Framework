using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using Microsoft.AspNetCore.Components.Rendering;

namespace Microsoft.AspNetCore.Components.Forms;

public static class EditContextDataAnnotationsExtensions
{
    /// <summary>Validates the model by its <c>[Required]</c>-style attributes: all of it on submit, one property when it changes.</summary>
    public static IDisposable EnableDataAnnotationsValidation(this EditContext editContext, IServiceProvider? serviceProvider = null) =>
        new Subscription(editContext, serviceProvider);

    private sealed class Subscription : IDisposable
    {
        private readonly EditContext _context;
        private readonly IServiceProvider? _services;
        private readonly ValidationMessageStore _messages;

        public Subscription(EditContext context, IServiceProvider? services)
        {
            ArgumentNullException.ThrowIfNull(context);
            _context = context;
            _services = services;
            _messages = new ValidationMessageStore(context);
            context.OnFieldChanged += FieldChanged;
            context.OnValidationRequested += ValidationRequested;
        }

        private void FieldChanged(object? sender, FieldChangedEventArgs e)
        {
            var field = e.FieldIdentifier;
            var property = field.Model.GetType().GetProperty(field.FieldName);
            if (property is null) return;
            var results = new List<ValidationResult>();
            Validator.TryValidateProperty(property.GetValue(field.Model), new ValidationContext(field.Model, _services, null) { MemberName = property.Name }, results);
            _messages.Clear(field);
            foreach (var r in results) _messages.Add(field, r.ErrorMessage ?? "");
            _context.NotifyValidationStateChanged();
        }

        private void ValidationRequested(object? sender, ValidationRequestedEventArgs e)
        {
            var results = new List<ValidationResult>();
            Validator.TryValidateObject(_context.Model, new ValidationContext(_context.Model, _services, null), results, true);
            _messages.Clear();
            foreach (var r in results)
            {
                var any = false;
                foreach (var name in r.MemberNames)
                {
                    any = true;
                    _messages.Add(_context.Field(name), r.ErrorMessage ?? "");
                }
                if (!any) _messages.Add(_context.Field(""), r.ErrorMessage ?? "");
            }
            _context.NotifyValidationStateChanged();
        }

        public void Dispose()
        {
            _messages.Clear();
            _context.OnFieldChanged -= FieldChanged;
            _context.OnValidationRequested -= ValidationRequested;
            _context.NotifyValidationStateChanged();
        }
    }
}

/// <summary>Adds data annotations validation to the <see cref="EditForm"/> it is in.</summary>
public class DataAnnotationsValidator : ComponentBase, IDisposable
{
    private EditContext? _context;
    private IDisposable? _subscription;

    [CascadingParameter] private EditContext? CurrentEditContext { get; set; }
    [Inject] private IServiceProvider Services { get; set; } = null!;

    protected override void OnParametersSet()
    {
        if (CurrentEditContext is null)
            throw new InvalidOperationException("DataAnnotationsValidator requires a cascading parameter of type EditContext. For example, you can use DataAnnotationsValidator inside an EditForm.");
        if (ReferenceEquals(_context, CurrentEditContext)) return;
        _subscription?.Dispose();
        _context = CurrentEditContext;
        _subscription = _context.EnableDataAnnotationsValidation(Services);
    }

    protected virtual void Dispose(bool disposing)
    {
    }

    void IDisposable.Dispose()
    {
        _subscription?.Dispose();
        _subscription = null;
        Dispose(true);
    }
}

/// <summary>What shows messages: re-renders when they change, and lets go of the form when it leaves.</summary>
public abstract class ValidationDisplay : ComponentBase, IDisposable
{
    private EditContext? _context;

    [CascadingParameter] protected EditContext? CurrentEditContext { get; set; }

    [Parameter(CaptureUnmatchedValues = true)] public IReadOnlyDictionary<string, object>? AdditionalAttributes { get; set; }

    protected override void OnParametersSet()
    {
        if (ReferenceEquals(_context, CurrentEditContext)) return;
        Detach();
        _context = CurrentEditContext;
        if (_context is not null) _context.OnValidationStateChanged += OnChanged;
    }

    private void OnChanged(object? sender, ValidationStateChangedEventArgs e) => StateHasChanged();

    private void Detach()
    {
        if (_context is not null) _context.OnValidationStateChanged -= OnChanged;
        _context = null;
    }

    void IDisposable.Dispose() => Detach();
}

/// <summary>Lists every validation message in the form, or those of <see cref="Model"/> itself.</summary>
public class ValidationSummary : ValidationDisplay
{
    [Parameter] public object? Model { get; set; }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (CurrentEditContext is null) return;
        var messages = Model is null ? CurrentEditContext.GetValidationMessages() : CurrentEditContext.GetValidationMessages(new FieldIdentifier(Model, ""));
        var any = false;
        foreach (var m in messages)
        {
            if (!any)
            {
                builder.OpenElement(0, "ul");
                builder.AddAttribute(1, "class", "validation-errors");
                builder.AddMultipleAttributes(2, AdditionalAttributes!);
                any = true;
            }
            builder.OpenElement(3, "li");
            builder.AddAttribute(4, "class", "validation-message");
            builder.AddContent(5, m);
            builder.CloseElement();
        }
        if (any) builder.CloseElement();
    }
}

/// <summary>The messages for one field: <c>For="() =&gt; model.Name"</c>, or <c>Field="Name"</c>.</summary>
public class ValidationMessage : ValidationDisplay
{
    private Expression<Func<object?>>? _for;
    private FieldIdentifier _field;

    [Parameter] public Expression<Func<object?>>? For { get; set; }
    [Parameter] public string? Field { get; set; }

    protected override void OnParametersSet()
    {
        base.OnParametersSet();
        if (For is not null && !ReferenceEquals(For, _for))
        {
            _for = For;
            _field = FieldIdentifier.Create(For);
        }
        else if (For is null && CurrentEditContext is not null)
        {
            _field = CurrentEditContext.Field(Field ?? throw new InvalidOperationException("ValidationMessage requires a value for the For or the Field parameter."));
        }
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (CurrentEditContext is null) return;
        foreach (var m in CurrentEditContext.GetValidationMessages(_field))
        {
            builder.OpenElement(0, "div");
            builder.AddAttribute(1, "class", "validation-message");
            builder.AddMultipleAttributes(2, AdditionalAttributes!);
            builder.AddContent(3, m);
            builder.CloseElement();
        }
    }
}
