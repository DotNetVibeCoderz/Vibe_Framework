using System.Collections.ObjectModel;
using System.Reflection;

// The expression trees a C# compiler builds for `Expression<Func<...>>`
// parameters: ValidationMessage's `For="() => model.Name"`, a query builder's
// `x => x.Price > 10`. They can be read, printed and walked with a visitor,
// but not compiled: see Expression<TDelegate>.Compile.
namespace System.Linq.Expressions;

// The numbers are .NET's; a switch in a compiled library has them inlined.
public enum ExpressionType
{
    Add = 0, AddChecked = 1, And = 2, AndAlso = 3, ArrayLength = 4, ArrayIndex = 5, Call = 6, Coalesce = 7, Conditional = 8,
    Constant = 9, Convert = 10, ConvertChecked = 11, Divide = 12, Equal = 13, ExclusiveOr = 14, GreaterThan = 15,
    GreaterThanOrEqual = 16, Invoke = 17, Lambda = 18, LeftShift = 19, LessThan = 20, LessThanOrEqual = 21, ListInit = 22,
    MemberAccess = 23, MemberInit = 24, Modulo = 25, Multiply = 26, MultiplyChecked = 27, Negate = 28, UnaryPlus = 29,
    NegateChecked = 30, New = 31, NewArrayInit = 32, NewArrayBounds = 33, Not = 34, NotEqual = 35, Or = 36, OrElse = 37,
    Parameter = 38, Power = 39, Quote = 40, RightShift = 41, Subtract = 42, SubtractChecked = 43, TypeAs = 44, TypeIs = 45,
}

public abstract class Expression
{
    protected Expression(ExpressionType nodeType, Type type)
    {
        NodeType = nodeType;
        Type = type;
    }

    public virtual ExpressionType NodeType { get; }
    public virtual Type Type { get; }

    protected internal virtual Expression Accept(ExpressionVisitor visitor) => this;

    internal static Expression[] List(IEnumerable<Expression>? items) => items is null ? [] : items.ToArray();

    public static ConstantExpression Constant(object? value) => new(value, value?.GetType() ?? typeof(object));
    public static ConstantExpression Constant(object? value, Type type) => new(value, type);
    public static ParameterExpression Parameter(Type type) => new(type, null);
    public static ParameterExpression Parameter(Type type, string? name) => new(type, name);
    public static ParameterExpression Variable(Type type, string? name) => new(type, name);

    public static MemberExpression Field(Expression? expression, FieldInfo field) => new(expression, field, field.FieldType);

    public static MemberExpression Field(Expression expression, string fieldName) =>
        Field(expression, expression.Type.GetField(fieldName) ?? throw new ArgumentException($"'{fieldName}' is not a field of {expression.Type}"));

    public static MemberExpression Property(Expression? expression, PropertyInfo property) => new(expression, property, property.PropertyType);

    public static MemberExpression Property(Expression expression, string propertyName) =>
        Property(expression, expression.Type.GetProperty(propertyName) ?? throw new ArgumentException($"'{propertyName}' is not a property of {expression.Type}"));

    public static MemberExpression PropertyOrField(Expression expression, string propertyOrFieldName) =>
        expression.Type.GetProperty(propertyOrFieldName) is { } p ? Property(expression, p) : Field(expression, propertyOrFieldName);

    /// <summary>What the compiler calls: the property is named by its getter.</summary>
    public static MemberExpression Property(Expression? expression, MethodInfo propertyAccessor)
    {
        var name = propertyAccessor.Name;
        var property = name.StartsWith("get_") || name.StartsWith("set_") ? Find(propertyAccessor.DeclaringType, name.Substring(4)) : null;
        if (property is null) throw new ArgumentException($"The method '{propertyAccessor.DeclaringType}.{name}' is not a property accessor");
        return new MemberExpression(expression, property, property.PropertyType);
    }

    private static PropertyInfo? Find(Type? type, string name)
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        return type?.GetProperties(all).FirstOrDefault(p => p.Name == name);
    }

    public static MemberExpression MakeMemberAccess(Expression? expression, MemberInfo member) => member switch
    {
        FieldInfo f => Field(expression, f),
        PropertyInfo p => Property(expression, p),
        _ => throw new ArgumentException("The member must be a field or a property"),
    };

    public static MethodCallExpression Call(Expression? instance, MethodInfo method, params Expression[]? arguments) => new(instance, method, arguments ?? []);
    public static MethodCallExpression Call(Expression? instance, MethodInfo method, IEnumerable<Expression>? arguments) => new(instance, method, List(arguments));
    public static MethodCallExpression Call(Expression? instance, MethodInfo method) => new(instance, method, []);
    public static MethodCallExpression Call(MethodInfo method, params Expression[]? arguments) => new(null, method, arguments ?? []);
    public static MethodCallExpression Call(MethodInfo method, Expression arg0) => new(null, method, [arg0]);
    public static MethodCallExpression Call(MethodInfo method, Expression arg0, Expression arg1) => new(null, method, [arg0, arg1]);
    public static MethodCallExpression Call(Expression? instance, MethodInfo method, Expression arg0, Expression arg1) => new(instance, method, [arg0, arg1]);

    public static UnaryExpression MakeUnary(ExpressionType unaryType, Expression operand, Type type) => new(unaryType, operand, type, null);
    public static UnaryExpression Convert(Expression expression, Type type) => new(ExpressionType.Convert, expression, type, null);
    public static UnaryExpression Convert(Expression expression, Type type, MethodInfo? method) => new(ExpressionType.Convert, expression, type, method);
    public static UnaryExpression ConvertChecked(Expression expression, Type type) => new(ExpressionType.ConvertChecked, expression, type, null);
    public static UnaryExpression TypeAs(Expression expression, Type type) => new(ExpressionType.TypeAs, expression, type, null);
    public static UnaryExpression Not(Expression expression) => new(ExpressionType.Not, expression, expression.Type, null);
    public static UnaryExpression Not(Expression expression, MethodInfo? method) => new(ExpressionType.Not, expression, expression.Type, method);
    public static UnaryExpression Negate(Expression expression) => new(ExpressionType.Negate, expression, expression.Type, null);
    public static UnaryExpression Negate(Expression expression, MethodInfo? method) => new(ExpressionType.Negate, expression, expression.Type, method);
    public static UnaryExpression Quote(Expression expression) => new(ExpressionType.Quote, expression, expression.Type, null);
    public static UnaryExpression ArrayLength(Expression array) => new(ExpressionType.ArrayLength, array, typeof(int), null);
    public static TypeBinaryExpression TypeIs(Expression expression, Type type) => new(expression, type);

    public static BinaryExpression ArrayIndex(Expression array, Expression index) =>
        new(ExpressionType.ArrayIndex, array, index, array.Type.GetElementType() ?? typeof(object), null);

    public static BinaryExpression MakeBinary(ExpressionType binaryType, Expression left, Expression right) => Binary(binaryType, left, right, null);

    internal static BinaryExpression Binary(ExpressionType node, Expression left, Expression right, MethodInfo? method)
    {
        var type = node switch
        {
            ExpressionType.Equal or ExpressionType.NotEqual or ExpressionType.LessThan or ExpressionType.LessThanOrEqual
                or ExpressionType.GreaterThan or ExpressionType.GreaterThanOrEqual or ExpressionType.AndAlso
                or ExpressionType.OrElse => typeof(bool),
            ExpressionType.Coalesce => right.Type,
            _ => method?.ReturnType ?? left.Type,
        };
        return new BinaryExpression(node, left, right, type, method);
    }

    public static BinaryExpression Add(Expression left, Expression right) => Binary(ExpressionType.Add, left, right, null);
    public static BinaryExpression Add(Expression left, Expression right, MethodInfo? method) => Binary(ExpressionType.Add, left, right, method);
    public static BinaryExpression AddChecked(Expression left, Expression right) => Binary(ExpressionType.AddChecked, left, right, null);
    public static BinaryExpression Subtract(Expression left, Expression right) => Binary(ExpressionType.Subtract, left, right, null);
    public static BinaryExpression Subtract(Expression left, Expression right, MethodInfo? method) => Binary(ExpressionType.Subtract, left, right, method);
    public static BinaryExpression Multiply(Expression left, Expression right) => Binary(ExpressionType.Multiply, left, right, null);
    public static BinaryExpression Multiply(Expression left, Expression right, MethodInfo? method) => Binary(ExpressionType.Multiply, left, right, method);
    public static BinaryExpression Divide(Expression left, Expression right) => Binary(ExpressionType.Divide, left, right, null);
    public static BinaryExpression Divide(Expression left, Expression right, MethodInfo? method) => Binary(ExpressionType.Divide, left, right, method);
    public static BinaryExpression Modulo(Expression left, Expression right) => Binary(ExpressionType.Modulo, left, right, null);
    public static BinaryExpression Modulo(Expression left, Expression right, MethodInfo? method) => Binary(ExpressionType.Modulo, left, right, method);
    public static BinaryExpression And(Expression left, Expression right) => Binary(ExpressionType.And, left, right, null);
    public static BinaryExpression Or(Expression left, Expression right) => Binary(ExpressionType.Or, left, right, null);
    public static BinaryExpression ExclusiveOr(Expression left, Expression right) => Binary(ExpressionType.ExclusiveOr, left, right, null);
    public static BinaryExpression LeftShift(Expression left, Expression right) => Binary(ExpressionType.LeftShift, left, right, null);
    public static BinaryExpression RightShift(Expression left, Expression right) => Binary(ExpressionType.RightShift, left, right, null);
    public static BinaryExpression AndAlso(Expression left, Expression right) => Binary(ExpressionType.AndAlso, left, right, null);
    public static BinaryExpression OrElse(Expression left, Expression right) => Binary(ExpressionType.OrElse, left, right, null);
    public static BinaryExpression Coalesce(Expression left, Expression right) => Binary(ExpressionType.Coalesce, left, right, null);
    public static BinaryExpression Equal(Expression left, Expression right) => Binary(ExpressionType.Equal, left, right, null);
    public static BinaryExpression Equal(Expression left, Expression right, bool liftToNull, MethodInfo? method) => Binary(ExpressionType.Equal, left, right, method);
    public static BinaryExpression NotEqual(Expression left, Expression right) => Binary(ExpressionType.NotEqual, left, right, null);
    public static BinaryExpression NotEqual(Expression left, Expression right, bool liftToNull, MethodInfo? method) => Binary(ExpressionType.NotEqual, left, right, method);
    public static BinaryExpression LessThan(Expression left, Expression right) => Binary(ExpressionType.LessThan, left, right, null);
    public static BinaryExpression LessThan(Expression left, Expression right, bool liftToNull, MethodInfo? method) => Binary(ExpressionType.LessThan, left, right, method);
    public static BinaryExpression LessThanOrEqual(Expression left, Expression right) => Binary(ExpressionType.LessThanOrEqual, left, right, null);
    public static BinaryExpression LessThanOrEqual(Expression left, Expression right, bool liftToNull, MethodInfo? method) => Binary(ExpressionType.LessThanOrEqual, left, right, method);
    public static BinaryExpression GreaterThan(Expression left, Expression right) => Binary(ExpressionType.GreaterThan, left, right, null);
    public static BinaryExpression GreaterThan(Expression left, Expression right, bool liftToNull, MethodInfo? method) => Binary(ExpressionType.GreaterThan, left, right, method);
    public static BinaryExpression GreaterThanOrEqual(Expression left, Expression right) => Binary(ExpressionType.GreaterThanOrEqual, left, right, null);
    public static BinaryExpression GreaterThanOrEqual(Expression left, Expression right, bool liftToNull, MethodInfo? method) => Binary(ExpressionType.GreaterThanOrEqual, left, right, method);

    public static ConditionalExpression Condition(Expression test, Expression ifTrue, Expression ifFalse) => new(test, ifTrue, ifFalse);
    public static NewArrayExpression NewArrayInit(Type type, params Expression[] initializers) => new(type, initializers);
    public static NewArrayExpression NewArrayInit(Type type, IEnumerable<Expression> initializers) => new(type, List(initializers));
    public static NewExpression New(ConstructorInfo constructor) => new(constructor, []);
    public static NewExpression New(ConstructorInfo constructor, params Expression[]? arguments) => new(constructor, arguments ?? []);
    public static NewExpression New(ConstructorInfo constructor, IEnumerable<Expression>? arguments) => new(constructor, List(arguments));
    public static NewExpression New(ConstructorInfo constructor, IEnumerable<Expression>? arguments, params MemberInfo[]? members) => new(constructor, List(arguments));
    public static InvocationExpression Invoke(Expression expression, params Expression[]? arguments) => new(expression, arguments ?? []);

    public static Expression<TDelegate> Lambda<TDelegate>(Expression body, params ParameterExpression[]? parameters) => new(body, parameters ?? []);
    public static Expression<TDelegate> Lambda<TDelegate>(Expression body, IEnumerable<ParameterExpression>? parameters) => new(body, parameters is null ? [] : parameters.ToArray());
}

public sealed class ConstantExpression : Expression
{
    internal ConstantExpression(object? value, Type type) : base(ExpressionType.Constant, type) => Value = value;

    public object? Value { get; }

    protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitConstant(this);

    public override string ToString()
    {
        if (Value is null) return "null";
        if (Value is string s) return "\"" + s + "\"";
        var text = Value.ToString() ?? "";
        return text == Value.GetType().ToString() ? "value(" + text + ")" : text;
    }
}

public sealed class ParameterExpression : Expression
{
    internal ParameterExpression(Type type, string? name) : base(ExpressionType.Parameter, type) => Name = name;

    public string? Name { get; }

    protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitParameter(this);

    public override string ToString() => Name ?? "Param_0";
}

public sealed class MemberExpression : Expression
{
    internal MemberExpression(Expression? expression, MemberInfo member, Type type) : base(ExpressionType.MemberAccess, type)
    {
        Expression = expression;
        Member = member;
    }

    public Expression? Expression { get; }
    public MemberInfo Member { get; }

    public MemberExpression Update(Expression? expression) => expression == Expression ? this : new(expression, Member, Type);

    protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitMember(this);

    public override string ToString() => (Expression?.ToString() ?? Member.DeclaringType?.Name) + "." + Member.Name;
}

public sealed class MethodCallExpression : Expression
{
    internal MethodCallExpression(Expression? instance, MethodInfo method, Expression[] arguments) : base(ExpressionType.Call, method.ReturnType)
    {
        Object = instance;
        Method = method;
        Arguments = new ReadOnlyCollection<Expression>(arguments);
    }

    public Expression? Object { get; }
    public MethodInfo Method { get; }
    public ReadOnlyCollection<Expression> Arguments { get; }

    public MethodCallExpression Update(Expression? @object, IEnumerable<Expression>? arguments) => new(@object, Method, List(arguments));

    protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitMethodCall(this);

    public override string ToString() => (Object is null ? "" : Object + ".") + Method.Name + "(" + string.Join(", ", Arguments) + ")";
}

public sealed class UnaryExpression : Expression
{
    internal UnaryExpression(ExpressionType node, Expression operand, Type type, MethodInfo? method) : base(node, type)
    {
        Operand = operand;
        Method = method;
    }

    public Expression Operand { get; }
    public MethodInfo? Method { get; }

    public UnaryExpression Update(Expression operand) => operand == Operand ? this : new(NodeType, operand, Type, Method);

    protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitUnary(this);

    public override string ToString() => NodeType switch
    {
        ExpressionType.Negate => "-" + Operand,
        ExpressionType.Quote => Operand.ToString()!,
        ExpressionType.Not or ExpressionType.ArrayLength => NodeType + "(" + Operand + ")",
        _ => NodeType + "(" + Operand + ", " + Type.Name + ")",
    };
}

public sealed class BinaryExpression : Expression
{
    internal BinaryExpression(ExpressionType node, Expression left, Expression right, Type type, MethodInfo? method) : base(node, type)
    {
        Left = left;
        Right = right;
        Method = method;
    }

    public Expression Left { get; }
    public Expression Right { get; }
    public MethodInfo? Method { get; }

    public BinaryExpression Update(Expression left, LambdaExpression? conversion, Expression right) =>
        left == Left && right == Right ? this : new(NodeType, left, right, Type, Method);

    protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitBinary(this);

    public override string ToString()
    {
        if (NodeType == ExpressionType.ArrayIndex) return Left + "[" + Right + "]";
        var sign = NodeType switch
        {
            ExpressionType.Add or ExpressionType.AddChecked => "+",
            ExpressionType.Subtract or ExpressionType.SubtractChecked => "-",
            ExpressionType.Multiply or ExpressionType.MultiplyChecked => "*",
            ExpressionType.Divide => "/",
            ExpressionType.Modulo => "%",
            ExpressionType.And => "&",
            ExpressionType.Or => "|",
            ExpressionType.ExclusiveOr => "^",
            ExpressionType.LeftShift => "<<",
            ExpressionType.RightShift => ">>",
            ExpressionType.Equal => "==",
            ExpressionType.NotEqual => "!=",
            ExpressionType.LessThan => "<",
            ExpressionType.LessThanOrEqual => "<=",
            ExpressionType.GreaterThan => ">",
            ExpressionType.GreaterThanOrEqual => ">=",
            ExpressionType.Coalesce => "??",
            _ => NodeType.ToString(),
        };
        return "(" + Left + " " + sign + " " + Right + ")";
    }
}

public sealed class TypeBinaryExpression : Expression
{
    internal TypeBinaryExpression(Expression expression, Type operand) : base(ExpressionType.TypeIs, typeof(bool))
    {
        Expression = expression;
        TypeOperand = operand;
    }

    public Expression Expression { get; }
    public Type TypeOperand { get; }

    protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitTypeBinary(this);

    public override string ToString() => "(" + Expression + " Is " + TypeOperand.Name + ")";
}

public sealed class ConditionalExpression : Expression
{
    internal ConditionalExpression(Expression test, Expression ifTrue, Expression ifFalse) : base(ExpressionType.Conditional, ifTrue.Type)
    {
        Test = test;
        IfTrue = ifTrue;
        IfFalse = ifFalse;
    }

    public Expression Test { get; }
    public Expression IfTrue { get; }
    public Expression IfFalse { get; }

    protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitConditional(this);

    public override string ToString() => "IIF(" + Test + ", " + IfTrue + ", " + IfFalse + ")";
}

public sealed class NewArrayExpression : Expression
{
    internal readonly Type Element;

    internal NewArrayExpression(Type element, Expression[] items) : base(ExpressionType.NewArrayInit, typeof(Array))
    {
        Element = element;
        Expressions = new ReadOnlyCollection<Expression>(items);
    }

    public ReadOnlyCollection<Expression> Expressions { get; }

    protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitNewArray(this);

    public override string ToString() => "new [] {" + string.Join(", ", Expressions) + "}";
}

public sealed class NewExpression : Expression
{
    internal NewExpression(ConstructorInfo constructor, Expression[] arguments) : base(ExpressionType.New, constructor.DeclaringType!)
    {
        Constructor = constructor;
        Arguments = new ReadOnlyCollection<Expression>(arguments);
    }

    public ConstructorInfo Constructor { get; }
    public ReadOnlyCollection<Expression> Arguments { get; }

    protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitNew(this);

    public override string ToString() => "new " + Type.Name + "(" + string.Join(", ", Arguments) + ")";
}

public sealed class InvocationExpression : Expression
{
    internal InvocationExpression(Expression expression, Expression[] arguments) : base(ExpressionType.Invoke, typeof(object))
    {
        Expression = expression;
        Arguments = new ReadOnlyCollection<Expression>(arguments);
    }

    public Expression Expression { get; }
    public ReadOnlyCollection<Expression> Arguments { get; }

    protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitInvocation(this);

    public override string ToString() => "Invoke(" + Expression + (Arguments.Count == 0 ? "" : ", " + string.Join(", ", Arguments)) + ")";
}

public abstract class LambdaExpression : Expression
{
    internal LambdaExpression(Expression body, ParameterExpression[] parameters, Type type) : base(ExpressionType.Lambda, type)
    {
        Body = body;
        Parameters = new ReadOnlyCollection<ParameterExpression>(parameters);
    }

    public Expression Body { get; }
    public ReadOnlyCollection<ParameterExpression> Parameters { get; }
    public Type ReturnType => Body.Type;

    public override string ToString() =>
        (Parameters.Count == 1 ? Parameters[0].ToString() : "(" + string.Join(", ", Parameters) + ")") + " => " + Body;
}

public sealed class Expression<TDelegate> : LambdaExpression
{
    internal Expression(Expression body, ParameterExpression[] parameters) : base(body, parameters, typeof(TDelegate))
    {
    }

    public Expression<TDelegate> Update(Expression body, IEnumerable<ParameterExpression>? parameters) =>
        new(body, parameters is null ? [] : parameters.ToArray());

    protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitLambda(this);

    /// <summary>Not available: there is no code generator in the browser.</summary>
    public TDelegate Compile() => throw new NotSupportedException(
        "Expression.Compile() is not supported by Rustzor. Where the code has to run, take a Func<...> instead of an Expression<Func<...>>.");
}

public abstract class ExpressionVisitor
{
    public virtual Expression? Visit(Expression? node) => node?.Accept(this);

    private Expression[] All(ReadOnlyCollection<Expression> nodes) => nodes.Select(n => Visit(n)!).ToArray();

    protected internal virtual Expression VisitConstant(ConstantExpression node) => node;
    protected internal virtual Expression VisitParameter(ParameterExpression node) => node;
    protected internal virtual Expression VisitMember(MemberExpression node) => node.Update(Visit(node.Expression));
    protected internal virtual Expression VisitMethodCall(MethodCallExpression node) => new MethodCallExpression(Visit(node.Object), node.Method, All(node.Arguments));
    protected internal virtual Expression VisitUnary(UnaryExpression node) => node.Update(Visit(node.Operand)!);
    protected internal virtual Expression VisitBinary(BinaryExpression node) => node.Update(Visit(node.Left)!, null, Visit(node.Right)!);
    protected internal virtual Expression VisitTypeBinary(TypeBinaryExpression node) => new TypeBinaryExpression(Visit(node.Expression)!, node.TypeOperand);
    protected internal virtual Expression VisitConditional(ConditionalExpression node) => new ConditionalExpression(Visit(node.Test)!, Visit(node.IfTrue)!, Visit(node.IfFalse)!);
    protected internal virtual Expression VisitNewArray(NewArrayExpression node) => new NewArrayExpression(node.Element, All(node.Expressions));
    protected internal virtual Expression VisitNew(NewExpression node) => new NewExpression(node.Constructor, All(node.Arguments));
    protected internal virtual Expression VisitInvocation(InvocationExpression node) => new InvocationExpression(Visit(node.Expression)!, All(node.Arguments));
    protected internal virtual Expression VisitLambda<T>(Expression<T> node) => node.Update(Visit(node.Body)!, node.Parameters);
}
