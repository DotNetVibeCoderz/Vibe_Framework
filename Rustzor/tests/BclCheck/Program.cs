// Prints the same on .NET and on rustzor.wasm with the runtime/bcl assemblies.
// tests/bcl.sh runs both and compares. An argument-free program with a section
// per framework assembly; a section that throws says so and the rest go on.
var sections = new (string, Action)[]
{
    ("expressions", ExpressionChecks.Run),
    ("annotations", AnnotationChecks.Run),
    ("json", JsonChecks.Run),
    ("http", HttpChecks.Run),
};
foreach (var (name, run) in sections)
{
    Console.WriteLine("== " + name);
    try
    {
        run();
    }
    catch (Exception e)
    {
        Console.WriteLine("THREW " + e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace);
    }
}

Console.WriteLine("== later");
var later = HttpChecks.RunLater();
if (!OperatingSystem.IsBrowser()) later.Wait();
