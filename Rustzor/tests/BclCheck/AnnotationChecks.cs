using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

public static class AnnotationChecks
{
    public class Order : IValidatableObject
    {
        [Required, StringLength(8, MinimumLength = 3)]
        public string? Name { get; set; }

        [Range(1, 10)]
        public int Count { get; set; }

        [Range(typeof(decimal), "0.5", "99.5"), Display(Name = "Unit price")]
        public decimal Price { get; set; }

        [EmailAddress, DisplayName("E-mail")]
        public string? Mail { get; set; }

        [RegularExpression("[A-Z]{2}[0-9]+", ErrorMessage = "{0} looks like AB123")]
        public string? Code { get; set; }

        [MinLength(1), MaxLength(2)]
        public List<string> Tags { get; set; } = [];

        [Compare(nameof(Name))]
        public string? Again { get; set; }

        [CustomValidation(typeof(AnnotationChecks), nameof(Even))]
        public int Seats { get; set; }

        [Url] public string? Site { get; set; }
        [Phone] public string? Phone { get; set; }
        [CreditCard] public string? Card { get; set; }
        [AllowedValues("a", "b")] public string Kind { get; set; } = "a";

        public DateTime From { get; set; } = new(2026, 1, 2);
        public DateTime To { get; set; } = new(2026, 1, 3);

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (To < From) yield return new ValidationResult("To is before From", [nameof(To), nameof(From)]);
        }
    }

    public static ValidationResult? Even(int value, ValidationContext context) =>
        value % 2 == 0 ? ValidationResult.Success : new ValidationResult(context.DisplayName + " must be even", [context.MemberName!]);

    private static void Show(string title, Order order)
    {
        var results = new List<ValidationResult>();
        var ok = Validator.TryValidateObject(order, new ValidationContext(order), results, true);
        Console.WriteLine($"-- {title}: {ok}");
        foreach (var r in results) Console.WriteLine($"   {string.Join(",", r.MemberNames)}: {r.ErrorMessage}");
    }

    public static void Run()
    {
        var good = new Order { Name = "Budi", Again = "Budi", Count = 2, Price = 1.5m, Tags = ["x"] };
        Show("good", good);
        Show("empty", new Order());
        Show("wrong", new Order
        {
            Name = "ab", Count = 11, Price = 100m, Mail = "@x", Code = "ab", Tags = ["1", "2", "3"], Again = "zz", Seats = 3,
            Site = "www", Phone = "abc", Card = "4111111111111112", Kind = "c",
        });
        good.To = new DateTime(2025, 1, 1);
        Show("dates", good);

        var results = new List<ValidationResult>();
        var property = Validator.TryValidateProperty("", new ValidationContext(good) { MemberName = "Name" }, results);
        Console.WriteLine($"property: {property} {results[0].ErrorMessage}");
        try
        {
            var empty = new Order();
            Validator.ValidateObject(empty, new ValidationContext(empty), true);
        }
        catch (ValidationException e)
        {
            Console.WriteLine("threw: " + e.Message);
        }
        foreach (var (a, v) in new (ValidationAttribute, object?)[]
                 {
                     (new EmailAddressAttribute(), "a@b"), (new EmailAddressAttribute(), "a@b@c"), (new PhoneAttribute(), "+62 (21) 555-1234 ext 12"),
                     (new CreditCardAttribute(), "4111 1111 1111 1111"), (new UrlAttribute(), "HTTPS://x"), (new RangeAttribute(1.5, 2.5), 2),
                     (new RangeAttribute(1.5, 2.5), "2.6"), (new LengthAttribute(1, 2), "abc"), (new EnumDataTypeAttribute(typeof(DayOfWeek)), "Monday"),
                     (new FileExtensionsAttribute(), "a.PNG"), (new RequiredAttribute(), "  "), (new MaxLengthAttribute(2), new[] { 1, 2, 3 }),
                 })
            Console.WriteLine($"{a.GetType().Name} {v}: {a.IsValid(v)} / {a.FormatErrorMessage("F")}");
    }
}
