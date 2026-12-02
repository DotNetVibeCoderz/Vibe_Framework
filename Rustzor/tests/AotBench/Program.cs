// Numeric kernels: the shape of code Rustzor's AOT mode compiles. The output
// must be identical interpreted, AOT-compiled, and on .NET.
static class Kernels
{
    public static int Fib(int n) => n < 2 ? n : Fib(n - 1) + Fib(n - 2);

    public static int Sieve(int limit)
    {
        var composite = new byte[limit + 1];
        return SieveInto(composite, limit);
    }

    public static int SieveInto(byte[] composite, int limit)
    {
        var count = 0;
        for (var i = 2; i <= limit; i++)
        {
            if (composite[i] != 0) continue;
            count++;
            for (long j = (long)i * i; j <= limit; j += i) composite[j] = 1;
        }
        return count;
    }

    public static double MatMul(double[] a, double[] b, double[] c, int n)
    {
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
            {
                var sum = 0.0;
                for (var k = 0; k < n; k++) sum += a[i * n + k] * b[k * n + j];
                c[i * n + j] = sum;
            }
        var trace = 0.0;
        for (var i = 0; i < n; i++) trace += c[i * n + i];
        return trace;
    }

    public static int Mandelbrot(int width, int height, int maxIter)
    {
        var total = 0;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                double cr = x * 3.0 / width - 2.0, ci = y * 2.0 / height - 1.0, zr = 0, zi = 0;
                var n = 0;
                while (n < maxIter && zr * zr + zi * zi < 4.0)
                {
                    var t = zr * zr - zi * zi + cr;
                    zi = 2 * zr * zi + ci;
                    zr = t;
                    n++;
                }
                total += n;
            }
        return total;
    }

    public static long Collatz(long start)
    {
        long steps = 0;
        while (start != 1) { start = (start & 1) == 0 ? start / 2 : 3 * start + 1; steps++; }
        return steps;
    }

    public static void InsertionSort(int[] items)
    {
        for (var i = 1; i < items.Length; i++)
        {
            var v = items[i];
            var j = i - 1;
            while (j >= 0 && items[j] > v) { items[j + 1] = items[j]; j--; }
            items[j + 1] = v;
        }
    }

    public static int Checked(int[] items, int index) => items[index];

    public static int Divide(int a, int b) => a / b;

    public static float Lerp(float a, float b, float t) => a + (b - a) * t;

    public static int Classify(int n)
    {
        switch (n % 4) { case 0: return 10; case 1: return 20; case 2: return 30; default: return Math.Max(n, 7); }
    }
}

struct Vec2
{
    public double X, Y;
    public Vec2(double x, double y) { X = x; Y = y; }
    public double Dot(Vec2 o) => X * o.X + Y * o.Y;
    public static Vec2 Add(Vec2 a, Vec2 b) => new Vec2(a.X + b.X, a.Y + b.Y);
}

struct Particle
{
    public Vec2 Position, Velocity;
    public int Hits;
}

enum Mode { Off, Slow, Fast }

sealed class Body
{
    public double Mass;
    public long Ticks;
    public int[] Counts = new int[4];
    public string Name = "body";
    public Mode Mode;
    public Body? Next;

    public double Energy(double v) => 0.5 * Mass * v * v;
}

static class World
{
    public static int Steps;
    public static double Gravity = 9.81;
    public static Particle[] Particles = new Particle[0];
    public static readonly string Greeting = "halo";

    public static void Step(Particle[] ps, double dt)
    {
        for (var i = 0; i < ps.Length; i++)
        {
            ref var p = ref ps[i];
            p.Velocity.Y -= Gravity * dt;
            p.Position = Vec2.Add(p.Position, new Vec2(p.Velocity.X * dt, p.Velocity.Y * dt));
            if (p.Position.Y < 0) { p.Position.Y = -p.Position.Y; p.Velocity.Y = -p.Velocity.Y * 0.9; p.Hits++; }
        }
        Steps++;
    }

    public static double Sum(Particle[] ps)
    {
        var s = 0.0;
        for (var i = 0; i < ps.Length; i++) s += ps[i].Position.Y + ps[i].Velocity.Dot(ps[i].Velocity);
        return s;
    }

    public static int Histogram(int[] values, int[] buckets)
    {
        for (var i = 0; i < values.Length; i++) buckets[values[i] & 3] += values[i];
        return buckets[0] - buckets[3];
    }

    public static long Walk(Body b, int turns)
    {
        long total = 0;
        for (var i = 0; i < turns; i++)
        {
            var node = b;
            while (node != null)
            {
                node.Ticks++;
                node.Counts[i & 3]++;
                total += node.Ticks + (node.Mode == Mode.Fast ? 2 : 1);
                node = node.Next;
            }
        }
        return total;
    }

    public static int Vowels(string s)
    {
        var n = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c == 'a' || c == 'e' || c == 'i' || c == 'o' || c == 'u') n++;
        }
        return n + (s == Greeting ? 100 : 0) + (string.IsNullOrEmpty(s) ? 1000 : 0);
    }

    public static string Pick(int n) => n > 0 ? "plus" : n < 0 ? "minus" : "";

    public static int Depth(int n) => n == 0 ? 0 : 1 + Depth(n - 1);

    public static float Smooth(float[] xs)
    {
        var acc = 0f;
        for (var i = 0; i < xs.Length; i++) acc = acc * 0.75f + xs[i] * 0.1f;
        return acc;
    }

    public static int Clamped(double x, int lo, int hi) => Math.Clamp((int)x, lo, hi);

    public static int[] Squares(int n)
    {
        var a = new int[n];
        for (var i = 0; i < n; i++) a[i] = i * i;
        return a;
    }

    public static double Mathy(double x) => Math.Sqrt(x) + Math.Sin(x) * Math.Cos(x) + Math.Pow(x, 1.5) + Math.Abs(-x) + Math.Floor(x * 3.3) + Math.Log(x + 1);

    public static int Guarded(int x)
    {
        if (x < 0) throw new ArgumentException("x must not be negative");
        return x * 2;
    }

    public static int NameLength(Body? b) => b!.Name.Length;
}

static class P
{
    static void Main()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Console.WriteLine("fib " + Kernels.Fib(24));
        Console.WriteLine("sieve " + Kernels.Sieve(200000));
        const int n = 48;
        var a = new double[n * n]; var b = new double[n * n]; var c = new double[n * n];
        for (var i = 0; i < n * n; i++) { a[i] = i % 7 * 0.5; b[i] = i % 5 * 0.25; }
        Console.WriteLine("matmul " + Kernels.MatMul(a, b, c, n).ToString("F3") + " c[5]=" + c[5]);
        Console.WriteLine("mandel " + Kernels.Mandelbrot(120, 80, 200));
        long best = 0; for (long s = 1; s < 3000; s++) best = Math.Max(best, Kernels.Collatz(s));
        Console.WriteLine("collatz " + best);
        var items = new int[600]; for (var i = 0; i < items.Length; i++) items[i] = (i * 7919) % 1000;
        Kernels.InsertionSort(items);
        Console.WriteLine("sorted " + items[0] + "," + items[299] + "," + items[599]);
        Console.WriteLine("lerp " + Kernels.Lerp(1f, 3f, 0.25f));
        Console.WriteLine("switch " + Kernels.Classify(5) + "," + Kernels.Classify(7) + "," + Kernels.Classify(8));
        try { Kernels.Checked(items, 600); } catch (IndexOutOfRangeException) { Console.WriteLine("bounds ok"); }
        try { Kernels.Divide(1, 0); } catch (DivideByZeroException) { Console.WriteLine("divzero ok"); }

        var ps = new Particle[64];
        for (var i = 0; i < ps.Length; i++) ps[i].Position = new Vec2(i, 10 + i % 5);
        for (var i = 0; i < ps.Length; i++) ps[i].Velocity = new Vec2(i * 0.1, 0);
        World.Particles = ps;
        for (var t = 0; t < 400; t++) World.Step(World.Particles, 0.01);
        var hits = 0; foreach (var q in ps) hits += q.Hits;
        Console.WriteLine("particles " + World.Sum(ps).ToString("F6") + " hits " + hits + " steps " + World.Steps + " p7 " + ps[7].Position.Y.ToString("F6"));
        var values = new int[1000]; for (var i = 0; i < values.Length; i++) values[i] = (i * 31) % 97;
        var buckets = new int[4];
        Console.WriteLine("histogram " + World.Histogram(values, buckets) + " " + string.Join(",", buckets));
        var chain = new Body { Mass = 2, Mode = Mode.Fast, Next = new Body { Mass = 3, Next = new Body { Mass = 4, Mode = Mode.Slow } } };
        Console.WriteLine("walk " + World.Walk(chain, 500) + " " + chain.Next!.Next!.Ticks + " " + string.Join(",", chain.Counts) + " energy " + chain.Energy(3));
        Console.WriteLine("vowels " + World.Vowels("the quick brown fox jumps over the lazy dog") + " " + World.Vowels("halo") + " " + World.Vowels(""));
        Console.WriteLine("pick [" + World.Pick(3) + "][" + World.Pick(-3) + "][" + World.Pick(0) + "] " + (World.Pick(0) == string.Empty));
        Console.WriteLine("depth " + World.Depth(2000));
        var xs = new float[50]; for (var i = 0; i < xs.Length; i++) xs[i] = i * 0.3f;
        Console.WriteLine("smooth " + World.Smooth(xs).ToString("R"));
        Console.WriteLine("clamped " + World.Clamped(1e12, -5, 5) + "," + World.Clamped(double.NaN, -5, 5) + "," + World.Clamped(-1e12, -5, 5));
        try { World.Clamped(1, 5, -5); } catch (ArgumentException e) { Console.WriteLine("clamp: " + e.Message); }
        var sq = World.Squares(20);
        Console.WriteLine("squares " + sq.Length + " " + sq[19]);
        Console.WriteLine("mathy " + World.Mathy(2.5).ToString("R"));
        Console.WriteLine("guarded " + World.Guarded(21));
        try { World.Guarded(-1); } catch (ArgumentException e) { Console.WriteLine("guard: " + e.Message); }
        try { World.NameLength(null); } catch (NullReferenceException) { Console.WriteLine("null ok"); }
        Console.WriteLine("name " + World.NameLength(chain));

    }
}
