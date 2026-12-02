using System.Linq.Expressions;

class ExpressionChecks
{
    public class Item
    {
        public string Name { get; set; } = "";
        public Item? Parent { get; set; }
        public int Price { get; set; }
        public int Count = 0;
        public List<Item> Items { get; } = [];
        public string[] Tags { get; } = ["a", "b"];
    }

    private readonly Item _item = new() { Name = "kopi", Price = 12, Parent = new Item { Name = "menu" } };

    // What ValidationMessage does: the last member and the object it belongs to.
    private static string Describe<T>(Expression<Func<T>> path)
    {
        var body = path.Body is UnaryExpression { NodeType: ExpressionType.Convert } c ? c.Operand : path.Body;
        var member = (MemberExpression)body;
        return $"{member.Member.Name} of {member.Expression!.Type.Name}, {path.Body.NodeType}, {path.ReturnType.Name}";
    }

    private static string Show<T, R>(Expression<Func<T, R>> e) => e.ToString();

    private sealed class Renamer : ExpressionVisitor
    {
        public readonly List<string> Seen = [];

        protected override Expression VisitMember(MemberExpression node)
        {
            Seen.Add(node.Member.Name);
            return base.VisitMember(node);
        }

        protected override Expression VisitConstant(ConstantExpression node) => node.Value is int n ? Expression.Constant(n * 2) : node;
    }

    public static void Run() => new ExpressionChecks().Go();

    private void Go()
    {
        Console.WriteLine(Describe(() => _item.Name));
        Console.WriteLine(Describe(() => _item.Parent!.Name));
        Console.WriteLine(Describe(() => _item.Count));
        Console.WriteLine(Describe<object>(() => _item.Price));
        var local = _item;
        Console.WriteLine(Describe(() => local.Price));

        Console.WriteLine(Show((Item x) => x.Price > 10 && x.Name != "teh"));
        Console.WriteLine(Show((Item x) => x.Name.StartsWith("k") || !x.Name.Contains("o")));
        Console.WriteLine(Show((Item x) => x.Price * 2 + x.Count - 1));
        Console.WriteLine(Show((Item x) => x.Parent == null ? x.Name : x.Parent.Name));
        Console.WriteLine(Show((Item x) => x.Tags[0]));
        Console.WriteLine(Show((Item x) => x.Parent ?? x));
        Console.WriteLine(Show((int n) => n % 3 == 0));

        var parameter = Expression.Parameter(typeof(Item), "i");
        var built = Expression.Lambda<Func<Item, bool>>(
            Expression.GreaterThanOrEqual(Expression.Property(parameter, "Price"), Expression.Constant(5)), parameter);
        Console.WriteLine(built);
        var visitor = new Renamer();
        Console.WriteLine(visitor.Visit(built));
        Console.WriteLine(string.Join(",", visitor.Seen));
    }
}
