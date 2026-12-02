using System.Linq.Expressions;
using System.Reflection;

namespace Microsoft.AspNetCore.Components.Forms;

/// <summary>One field of a model: the object that has it, and its name.</summary>
public readonly struct FieldIdentifier : IEquatable<FieldIdentifier>
{
    public FieldIdentifier(object model, string fieldName)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(fieldName);
        if (model.GetType().IsValueType) throw new ArgumentException("The model must be a reference-typed object.", nameof(model));
        Model = model;
        FieldName = fieldName;
    }

    public object Model { get; }
    public string FieldName { get; }

    /// <summary>The field <c>() =&gt; order.Customer.Name</c> reads: <c>Name</c>, of the customer.</summary>
    public static FieldIdentifier Create<TField>(Expression<Func<TField>> accessor)
    {
        ArgumentNullException.ThrowIfNull(accessor);
        var body = accessor.Body;
        while (body is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } convert) body = convert.Operand;
        if (body is not MemberExpression member)
            throw new ArgumentException($"The provided expression contains a {body.GetType().Name} which is not supported. FieldIdentifier only supports simple member accessors (fields, properties) of an object.");
        var model = member.Expression is null ? null : Evaluate(member.Expression);
        if (model is null) throw new ArgumentException("The provided expression must evaluate to a non-null value.");
        return new FieldIdentifier(model, member.Member.Name);
    }

    /// <summary>The common shapes by hand: building a delegate per field and render would cost more than the render.</summary>
    private static object? Evaluate(Expression expression)
    {
        switch (expression)
        {
            case ConstantExpression c:
                return c.Value;
            case MemberExpression m:
                var owner = m.Expression is null ? null : Evaluate(m.Expression);
                if (m.Expression is not null && owner is null) return null;
                return m.Member switch
                {
                    FieldInfo f => f.GetValue(owner),
                    PropertyInfo p => p.GetValue(owner),
                    _ => throw new ArgumentException("Cannot read " + m.Member.Name + "."),
                };
            case UnaryExpression { NodeType: ExpressionType.Convert } u:
                return Evaluate(u.Operand);
            default:
                return Expression.Lambda<Func<object?>>(Expression.Convert(expression, typeof(object))).Compile()();
        }
    }

    public bool Equals(FieldIdentifier other) => ReferenceEquals(Model, other.Model) && FieldName == other.FieldName;
    public override bool Equals(object? obj) => obj is FieldIdentifier other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Model), FieldName);
}

public sealed class FieldChangedEventArgs(FieldIdentifier fieldIdentifier) : EventArgs
{
    public FieldIdentifier FieldIdentifier { get; } = fieldIdentifier;
}

public sealed class ValidationRequestedEventArgs : EventArgs
{
    public static new readonly ValidationRequestedEventArgs Empty = new();
}

public sealed class ValidationStateChangedEventArgs : EventArgs
{
    public static new readonly ValidationStateChangedEventArgs Empty = new();
}

/// <summary>
/// The state of a form: its model, which fields were edited, and validation
/// messages.
/// </summary>
/// <remarks>
/// A field is named by an expression as in Blazor (<c>() =&gt; model.Name</c>), or
/// by a string, which is a field of the model itself.
/// </remarks>
public sealed class EditContext
{
    private readonly HashSet<FieldIdentifier> _modified = new();
    internal readonly List<ValidationMessageStore> Stores = new();
    private readonly List<Func<EditContext, IEnumerable<KeyValuePair<string, string>>>> _validators = new();
    private ValidationMessageStore? _own;

    public EditContext(object model)
    {
        ArgumentNullException.ThrowIfNull(model);
        Model = model;
    }

    public object Model { get; }

    /// <summary>What the app keeps with the form.</summary>
    public Dictionary<object, object> Properties { get; } = new();

    public event EventHandler<FieldChangedEventArgs>? OnFieldChanged;
    public event EventHandler<ValidationRequestedEventArgs>? OnValidationRequested;
    public event EventHandler<ValidationStateChangedEventArgs>? OnValidationStateChanged;

    public FieldIdentifier Field(string fieldName) => new(Model, fieldName);

    /// <summary>Adds a validator: returns (field, message) pairs for every problem.</summary>
    public EditContext AddValidator(Func<EditContext, IEnumerable<KeyValuePair<string, string>>> validator)
    {
        _validators.Add(validator);
        return this;
    }

    public void NotifyFieldChanged(in FieldIdentifier fieldIdentifier)
    {
        _modified.Add(fieldIdentifier);
        OnFieldChanged?.Invoke(this, new FieldChangedEventArgs(fieldIdentifier));
    }

    public void NotifyFieldChanged(string field) => NotifyFieldChanged(Field(field));

    public void NotifyValidationStateChanged() => OnValidationStateChanged?.Invoke(this, ValidationStateChangedEventArgs.Empty);

    public bool IsModified() => _modified.Count > 0;
    public bool IsModified(in FieldIdentifier fieldIdentifier) => _modified.Contains(fieldIdentifier);
    public bool IsModified(string field) => IsModified(Field(field));
    public bool IsModified(Expression<Func<object?>> accessor) => IsModified(FieldIdentifier.Create(accessor));

    public void MarkAsUnmodified() => _modified.Clear();
    public void MarkAsUnmodified(in FieldIdentifier fieldIdentifier) => _modified.Remove(fieldIdentifier);

    public bool IsValid(in FieldIdentifier fieldIdentifier) => !GetValidationMessages(fieldIdentifier).Any();
    public bool IsValid(Expression<Func<object?>> accessor) => IsValid(FieldIdentifier.Create(accessor));

    /// <summary>Asks every validator, and says whether there is no message.</summary>
    public bool Validate()
    {
        _own?.Clear();
        OnValidationRequested?.Invoke(this, ValidationRequestedEventArgs.Empty);
        foreach (var v in _validators)
            foreach (var kv in v(this)) AddMessage(kv.Key, kv.Value);
        NotifyValidationStateChanged();
        return !GetValidationMessages().Any();
    }

    /// <summary>Adds a message of the app's own, gone again at the next <see cref="Validate"/>.</summary>
    public void AddMessage(string field, string message) => (_own ??= new ValidationMessageStore(this)).Add(Field(field), message);

    public void ClearMessages()
    {
        foreach (var store in Stores) store.Clear();
    }

    public IEnumerable<string> GetValidationMessages()
    {
        foreach (var store in Stores)
            foreach (var m in store.All()) yield return m;
    }

    public IEnumerable<string> GetValidationMessages(FieldIdentifier fieldIdentifier)
    {
        foreach (var store in Stores)
            foreach (var m in store[fieldIdentifier]) yield return m;
    }

    public IEnumerable<string> GetValidationMessages(string field) => GetValidationMessages(Field(field));
    public IEnumerable<string> GetValidationMessages(Expression<Func<object?>> accessor) => GetValidationMessages(FieldIdentifier.Create(accessor));

    public string FieldCssClass(in FieldIdentifier fieldIdentifier)
    {
        var invalid = GetValidationMessages(fieldIdentifier).Any();
        if (Properties.TryGetValue(typeof(FieldCssClassProvider), out var p) && p is FieldCssClassProvider provider) return provider.GetFieldCssClass(this, fieldIdentifier);
        return (_modified.Contains(fieldIdentifier) ? "modified " : "") + (invalid ? "invalid" : "valid");
    }

    public string FieldCssClass(string field) => FieldCssClass(Field(field));
    public string FieldCssClass(Expression<Func<object?>> accessor) => FieldCssClass(FieldIdentifier.Create(accessor));

    public void SetFieldCssClassProvider(FieldCssClassProvider fieldCssClassProvider) => Properties[typeof(FieldCssClassProvider)] = fieldCssClassProvider;
}

/// <summary>Chooses the CSS classes of an input by its state.</summary>
public class FieldCssClassProvider
{
    public virtual string GetFieldCssClass(EditContext editContext, in FieldIdentifier fieldIdentifier)
    {
        var valid = editContext.IsValid(fieldIdentifier);
        return (editContext.IsModified(fieldIdentifier) ? "modified " : "") + (valid ? "valid" : "invalid");
    }
}

/// <summary>The messages of one validator, which it can clear without touching another's.</summary>
public sealed class ValidationMessageStore
{
    private readonly Dictionary<FieldIdentifier, List<string>> _messages = new();

    public ValidationMessageStore(EditContext editContext)
    {
        ArgumentNullException.ThrowIfNull(editContext);
        editContext.Stores.Add(this);
    }

    public void Add(in FieldIdentifier fieldIdentifier, string message)
    {
        if (!_messages.TryGetValue(fieldIdentifier, out var list)) _messages[fieldIdentifier] = list = new List<string>();
        list.Add(message);
    }

    public void Add(in FieldIdentifier fieldIdentifier, IEnumerable<string> messages)
    {
        foreach (var message in messages) Add(fieldIdentifier, message);
    }

    public void Add(Expression<Func<object?>> accessor, string message) => Add(FieldIdentifier.Create(accessor), message);
    public void Add(Expression<Func<object?>> accessor, IEnumerable<string> messages) => Add(FieldIdentifier.Create(accessor), messages);

    public IEnumerable<string> this[FieldIdentifier fieldIdentifier] => _messages.TryGetValue(fieldIdentifier, out var list) ? list : Enumerable.Empty<string>();
    public IEnumerable<string> this[Expression<Func<object?>> accessor] => this[FieldIdentifier.Create(accessor)];

    internal IEnumerable<string> All()
    {
        foreach (var list in _messages.Values)
            foreach (var m in list) yield return m;
    }

    public void Clear() => _messages.Clear();
    public void Clear(in FieldIdentifier fieldIdentifier) => _messages.Remove(fieldIdentifier);
    public void Clear(Expression<Func<object?>> accessor) => Clear(FieldIdentifier.Create(accessor));
}
