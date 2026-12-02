using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Microsoft.AspNetCore.Components.Rendering;

namespace Microsoft.AspNetCore.Components.Forms;

/// <summary>A form bound to a model. Submitting runs validation and the matching callback.</summary>
public class EditForm : ComponentBase
{
    private EditContext? _context;

    [Parameter] public object? Model { get; set; }
    [Parameter] public EditContext? EditContext { get; set; }
    [Parameter] public RenderFragment<EditContext>? ChildContent { get; set; }
    [Parameter] public EventCallback<EditContext> OnSubmit { get; set; }
    [Parameter] public EventCallback<EditContext> OnValidSubmit { get; set; }
    [Parameter] public EventCallback<EditContext> OnInvalidSubmit { get; set; }

    /// <summary>Server-side form names and enhanced posts have no meaning here; accepted so Blazor markup compiles.</summary>
    [Parameter] public string? FormName { get; set; }
    [Parameter] public bool Enhance { get; set; }

    [Parameter(CaptureUnmatchedValues = true)] public IReadOnlyDictionary<string, object>? AdditionalAttributes { get; set; }

    protected override void OnParametersSet()
    {
        if (EditContext is null && Model is null) throw new InvalidOperationException("EditForm requires either an EditContext parameter, or a Model parameter, but not both.");
        if (EditContext is not null) _context = EditContext;
        else if (_context is null || !ReferenceEquals(_context.Model, Model)) _context = new EditContext(Model!);
    }

    private async Task HandleSubmit()
    {
        var ctx = _context!;
        if (OnSubmit.HasDelegate)
        {
            await OnSubmit.InvokeAsync(ctx);
            return;
        }
        if (ctx.Validate()) await OnValidSubmit.InvokeAsync(ctx);
        else await OnInvalidSubmit.InvokeAsync(ctx);
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "form");
        if (AdditionalAttributes is not null) builder.AddMultipleAttributes(1, AdditionalAttributes!);
        builder.AddAttribute(2, "onsubmit", EventCallback.Factory.Create(this, HandleSubmit));
        builder.AddEventPreventDefaultAttribute(3, "onsubmit", true);
        // A key, so another form's fields do not inherit this one's.
        builder.OpenComponent<CascadingValue<EditContext>>(4);
        builder.AddComponentParameter(5, "Value", _context);
        builder.AddComponentParameter(6, "IsFixed", true);
        builder.AddComponentParameter(7, "ChildContent", (RenderFragment)(b => b.AddContent(8, ChildContent, _context!)));
        builder.SetKey(_context);
        builder.CloseComponent();
        builder.CloseElement();
    }
}

/// <summary>The base of every input: a value, a ValueChanged callback, and the form it belongs to.</summary>
public abstract class InputBase<TValue> : ComponentBase, IDisposable
{
    private EditContext? _context;
    private ValidationMessageStore? _parsingMessages;
    private Expression<Func<TValue>>? _expression;
    private string? _field;
    private string? _unparsed;
    private bool _parsingFailed;

    [CascadingParameter] private EditContext? CascadedEditContext { get; set; }

    [Parameter] public TValue? Value { get; set; }
    [Parameter] public EventCallback<TValue> ValueChanged { get; set; }

    /// <summary>What <c>@bind-Value="model.Name"</c> passes besides the value: which field it is.</summary>
    [Parameter] public Expression<Func<TValue>>? ValueExpression { get; set; }

    /// <summary>The field's name, when there is no <c>@bind-Value</c> to take it from.</summary>
    [Parameter] public string? Field { get; set; }

    /// <summary>What the field is called in messages.</summary>
    [Parameter] public string? DisplayName { get; set; }

    [Parameter(CaptureUnmatchedValues = true)] public IReadOnlyDictionary<string, object>? AdditionalAttributes { get; set; }

    /// <summary>The rendered element, once there is one.</summary>
    public ElementReference? Element { get; protected set; }

    protected EditContext EditContext => _context!;
    protected FieldIdentifier FieldIdentifier { get; private set; }

    private bool HasField => _context is not null && FieldIdentifier.Model is not null;

    protected string NameForMessages => DisplayName ?? (FieldIdentifier.Model is null ? "value" : FieldIdentifier.FieldName);

    protected override void OnInitialized()
    {
        _context = CascadedEditContext;
        if (_context is not null) _context.OnValidationStateChanged += OnValidationStateChanged;
        base.OnInitialized();
    }

    public override Task SetParametersAsync(ParameterView parameters)
    {
        parameters.SetParameterProperties(this);
        if (Field is not null)
        {
            var context = _context ?? CascadedEditContext;
            if (context is not null && Field != _field) FieldIdentifier = context.Field(Field);
            _field = Field;
        }
        else if (ValueExpression is not null && !ReferenceEquals(ValueExpression, _expression))
        {
            _expression = ValueExpression;
            FieldIdentifier = FieldIdentifier.Create(ValueExpression);
        }
        return base.SetParametersAsync(ParameterView.Empty);
    }

    private void OnValidationStateChanged(object? sender, ValidationStateChangedEventArgs e) => StateHasChanged();

    protected string CssClass
    {
        get
        {
            string? cls = null;
            if (AdditionalAttributes is not null && AdditionalAttributes.TryGetValue("class", out var c)) cls = c?.ToString();
            if (!HasField) return cls ?? "";
            var state = _context!.FieldCssClass(FieldIdentifier);
            return string.IsNullOrEmpty(cls) ? state : cls + " " + state;
        }
    }

    protected TValue? CurrentValue
    {
        get => Value;
        set
        {
            if (EqualityComparer<TValue>.Default.Equals(value, Value)) return;
            _parsingFailed = false;
            Value = value;
            _ = ValueChanged.InvokeAsync(value);
            if (HasField) _context!.NotifyFieldChanged(FieldIdentifier);
        }
    }

    /// <summary>The value as the element shows it. Setting it parses, and a text that cannot be parsed is a validation message.</summary>
    protected string? CurrentValueAsString
    {
        get => _parsingFailed ? _unparsed : FormatValueAsString(Value);
        set
        {
            _unparsed = value;
            _parsingMessages?.Clear();
            string? message = null;
            bool failed;
            if (string.IsNullOrEmpty(value) && ValueText.AllowsNull(typeof(TValue)) && typeof(TValue) != typeof(string))
            {
                failed = false;
                CurrentValue = default;
            }
            else if (TryParseValueFromString(value, out var parsed, out message))
            {
                failed = false;
                CurrentValue = parsed;
            }
            else
            {
                failed = true;
                if (HasField)
                {
                    _parsingMessages ??= new ValidationMessageStore(_context!);
                    _parsingMessages.Add(FieldIdentifier, message ?? "The value is not valid.");
                    _context!.NotifyFieldChanged(FieldIdentifier);
                }
            }
            if ((failed || _parsingFailed) && _context is not null) _context.NotifyValidationStateChanged();
            _parsingFailed = failed;
        }
    }

    protected virtual string? FormatValueAsString(TValue? value) => ValueText.Format(value);

    protected abstract bool TryParseValueFromString(string? value, [MaybeNullWhen(false)] out TValue result, [NotNullWhen(false)] out string? validationErrorMessage);

    /// <summary>Parses as the value's own type, with <paramref name="message"/> (<c>{0}</c> is the field) when it is not one.</summary>
    private protected bool TryParse(string? value, string? format, string message, [MaybeNullWhen(false)] out TValue result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        if (ValueText.TryParse(value ?? "", typeof(TValue), format, out var parsed))
        {
            result = (TValue)parsed!;
            validationErrorMessage = null;
            return true;
        }
        result = default;
        validationErrorMessage = string.Format(message, NameForMessages);
        return false;
    }

    protected void AddCommonAttributes(RenderTreeBuilder builder, int sequence)
    {
        if (AdditionalAttributes is not null)
        {
            foreach (var kv in AdditionalAttributes)
                if (kv.Key != "class") builder.AddAttribute(sequence, kv.Key, kv.Value);
        }
        var css = CssClass;
        if (css.Length > 0) builder.AddAttribute(sequence + 1, "class", css);
        if (HasField && _context!.GetValidationMessages(FieldIdentifier).Any()) builder.AddAttribute(sequence + 2, "aria-invalid", "true");
    }

    private protected void Capture(RenderTreeBuilder builder, int sequence) => builder.AddElementReferenceCapture(sequence, e => Element = e);

    protected EventCallback<ChangeEventArgs> ChangeHandler() =>
        EventCallback.Factory.Create<ChangeEventArgs>(this, e => CurrentValueAsString = e.Value?.ToString());

    protected virtual void Dispose(bool disposing)
    {
    }

    void IDisposable.Dispose()
    {
        if (_context is not null) _context.OnValidationStateChanged -= OnValidationStateChanged;
        _parsingMessages?.Clear();
        Dispose(true);
    }
}

public class InputText : InputBase<string?>
{
    /// <summary>Takes each keystroke rather than waiting for the field to be left.</summary>
    [Parameter] public bool Immediate { get; set; }

    protected override bool TryParseValueFromString(string? value, out string? result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        result = value;
        validationErrorMessage = null;
        return true;
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "input");
        AddCommonAttributes(builder, 1);
        builder.AddAttribute(4, "value", CurrentValueAsString);
        builder.AddAttribute(5, Immediate ? "oninput" : "onchange", ChangeHandler());
        Capture(builder, 6);
        builder.CloseElement();
    }
}

public class InputTextArea : InputBase<string?>
{
    protected override bool TryParseValueFromString(string? value, out string? result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        result = value;
        validationErrorMessage = null;
        return true;
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "textarea");
        AddCommonAttributes(builder, 1);
        builder.AddAttribute(4, "value", CurrentValueAsString);
        builder.AddAttribute(5, "onchange", ChangeHandler());
        Capture(builder, 6);
        builder.CloseElement();
    }
}

public class InputNumber<TValue> : InputBase<TValue>
{
    /// <summary>The message when the text is no such number; <c>{0}</c> is the field's name.</summary>
    [Parameter] public string ParsingErrorMessage { get; set; } = "The {0} field must be a number.";

    protected override bool TryParseValueFromString(string? value, [MaybeNullWhen(false)] out TValue result, [NotNullWhen(false)] out string? validationErrorMessage) =>
        TryParse(value, null, ParsingErrorMessage, out result, out validationErrorMessage);

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "input");
        builder.AddAttribute(1, "type", "number");
        if (AdditionalAttributes is null || !AdditionalAttributes.ContainsKey("step")) builder.AddAttribute(2, "step", "any");
        AddCommonAttributes(builder, 3);
        builder.AddAttribute(6, "value", CurrentValueAsString);
        builder.AddAttribute(7, "onchange", ChangeHandler());
        Capture(builder, 8);
        builder.CloseElement();
    }
}

public enum InputDateType
{
    Date,
    DateTimeLocal,
    Month,
    Time,
}

/// <summary>A date, a month, a time or both, as <c>DateTime</c>, <c>DateTimeOffset</c>, <c>DateOnly</c> or <c>TimeOnly</c>.</summary>
public class InputDate<TValue> : InputBase<TValue>
{
    [Parameter] public InputDateType Type { get; set; } = InputDateType.Date;

    /// <summary>The message when the text is no date; <c>{0}</c> is the field's name.</summary>
    [Parameter] public string ParsingErrorMessage { get; set; } = "";

    private string Format => Type switch
    {
        InputDateType.DateTimeLocal => "yyyy-MM-ddTHH:mm:ss",
        InputDateType.Month => "yyyy-MM",
        InputDateType.Time => "HH:mm:ss",
        _ => "yyyy-MM-dd",
    };

    protected override string? FormatValueAsString(TValue? value) => ValueText.Format(value, Format);

    protected override bool TryParseValueFromString(string? value, [MaybeNullWhen(false)] out TValue result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        var message = ParsingErrorMessage.Length > 0 ? ParsingErrorMessage : Type switch
        {
            InputDateType.DateTimeLocal => "The {0} field must be a date and time.",
            InputDateType.Month => "The {0} field must be a year and month.",
            InputDateType.Time => "The {0} field must be a time.",
            _ => "The {0} field must be a date.",
        };
        return TryParse(value, Format, message, out result, out validationErrorMessage);
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "input");
        builder.AddAttribute(1, "type", Type switch
        {
            InputDateType.DateTimeLocal => "datetime-local",
            InputDateType.Month => "month",
            InputDateType.Time => "time",
            _ => "date",
        });
        AddCommonAttributes(builder, 2);
        builder.AddAttribute(5, "value", CurrentValueAsString);
        builder.AddAttribute(6, "onchange", ChangeHandler());
        Capture(builder, 7);
        builder.CloseElement();
    }
}

public class InputCheckbox : InputBase<bool>
{
    protected override bool TryParseValueFromString(string? value, out bool result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        result = value is "true" or "True" or "on";
        validationErrorMessage = null;
        return true;
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "input");
        builder.AddAttribute(1, "type", "checkbox");
        AddCommonAttributes(builder, 2);
        builder.AddAttribute(5, "checked", Value);
        builder.AddAttribute(6, "onchange", EventCallback.Factory.Create<ChangeEventArgs>(this, e => CurrentValue = BindConverter.ToBool(e.Value)));
        Capture(builder, 7);
        builder.CloseElement();
    }
}

/// <summary>A select. With an array as its value it takes several.</summary>
public class InputSelect<TValue> : InputBase<TValue>
{
    private readonly bool _multiple = typeof(TValue).IsArray;

    [Parameter] public RenderFragment? ChildContent { get; set; }

    protected override string? FormatValueAsString(TValue? value) => ValueText.Format(value) ?? (_multiple ? "[]" : null);

    protected override bool TryParseValueFromString(string? value, [MaybeNullWhen(false)] out TValue result, [NotNullWhen(false)] out string? validationErrorMessage) =>
        TryParse(value, null, "The {0} field is not valid.", out result, out validationErrorMessage);

    private void Chosen(ChangeEventArgs e)
    {
        if (!_multiple) CurrentValueAsString = e.Value?.ToString();
        else if (ValueText.TryConvert(e.Value, typeof(TValue), null, out var items)) CurrentValue = (TValue)items!;
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "select");
        AddCommonAttributes(builder, 1);
        if (_multiple) builder.AddAttribute(4, "multiple", true);
        builder.AddAttribute(5, "value", CurrentValueAsString);
        builder.AddAttribute(6, "onchange", EventCallback.Factory.Create<ChangeEventArgs>(this, Chosen));
        Capture(builder, 7);
        builder.AddContent(8, ChildContent);
        builder.CloseElement();
    }
}

/// <summary>What the radio buttons of a group share.</summary>
internal sealed class InputRadioContext(InputRadioContext? parent)
{
    public readonly InputRadioContext? Parent = parent;
    public string Name = "";
    public string? Current;
    public string Css = "";
    public EventCallback<ChangeEventArgs> Changed;

    public InputRadioContext? Find(string name)
    {
        for (var c = this; c is not null; c = c.Parent)
            if (c.Name == name) return c;
        return null;
    }
}

/// <summary>Radio buttons for one value; the <see cref="InputRadio{TValue}"/>s go anywhere inside.</summary>
public class InputRadioGroup<TValue> : InputBase<TValue>
{
    private static int _count;

    private readonly string _defaultName = "rz-radio-" + ++_count;
    private InputRadioContext? _radios;

    [CascadingParameter] private InputRadioContext? Outer { get; set; }

    [Parameter] public RenderFragment? ChildContent { get; set; }

    /// <summary>The buttons' <c>name</c>; one of its own unless given.</summary>
    [Parameter] public string? Name { get; set; }

    protected override void OnParametersSet() => _radios ??= new InputRadioContext(Outer);

    protected override bool TryParseValueFromString(string? value, [MaybeNullWhen(false)] out TValue result, [NotNullWhen(false)] out string? validationErrorMessage) =>
        TryParse(value, null, "The {0} field is not valid.", out result, out validationErrorMessage);

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        _radios!.Name = Name ?? _defaultName;
        _radios.Current = CurrentValueAsString;
        _radios.Css = CssClass;
        _radios.Changed = ChangeHandler();
        builder.OpenComponent<CascadingValue<InputRadioContext>>(0);
        builder.AddComponentParameter(1, "Value", _radios);
        builder.AddComponentParameter(2, "ChildContent", ChildContent);
        builder.CloseComponent();
    }
}

/// <summary>One choice of an <see cref="InputRadioGroup{TValue}"/>.</summary>
public class InputRadio<TValue> : ComponentBase
{
    [CascadingParameter] private InputRadioContext? Cascaded { get; set; }

    [Parameter] public TValue? Value { get; set; }

    /// <summary>The group's name, to belong to an outer group.</summary>
    [Parameter] public string? Name { get; set; }

    [Parameter(CaptureUnmatchedValues = true)] public IReadOnlyDictionary<string, object>? AdditionalAttributes { get; set; }

    public ElementReference? Element { get; protected set; }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        var group = (Name is null ? Cascaded : Cascaded?.Find(Name))
            ?? throw new InvalidOperationException("InputRadio must have an ancestor InputRadioGroup" + (Name is null ? "." : " with a matching 'Name' property."));
        var value = ValueText.Format(Value);
        string? css = null;
        builder.OpenElement(0, "input");
        builder.AddAttribute(1, "type", "radio");
        if (AdditionalAttributes is not null)
        {
            foreach (var kv in AdditionalAttributes)
            {
                if (kv.Key == "class") css = kv.Value?.ToString();
                else builder.AddAttribute(2, kv.Key, kv.Value);
            }
        }
        css = string.IsNullOrEmpty(css) ? group.Css : (css + " " + group.Css).TrimEnd();
        if (css.Length > 0) builder.AddAttribute(3, "class", css);
        builder.AddAttribute(4, "name", group.Name);
        builder.AddAttribute(5, "value", value ?? "");
        builder.AddAttribute(6, "checked", value == group.Current);
        builder.AddAttribute(7, "onchange", group.Changed);
        builder.AddElementReferenceCapture(8, e => Element = e);
        builder.CloseElement();
    }
}
