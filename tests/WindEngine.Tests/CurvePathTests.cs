using System.Numerics;
using WindEngine.Animation;

internal static class CurvePathTests
{
    private static void Near(double actual, double expected, double tolerance = .0001)
    {
        if (!(Math.Abs(actual - expected) <= tolerance))
            throw new Exception($"Expected {expected} ± {tolerance}, got {actual}.");
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (ArgumentException) { return; }
        throw new Exception("Accepted invalid path or curve input.");
    }

    public static void Run()
    {
        Curve curve = Curve.FromJson("""
            [{"time":-1,"value":2,"mode":"step"},{"time":1,"value":4},
             {"time":3,"value":10,"mode":"hermite","out":2},{"time":5,"value":10,"in":-2}]
            """);
        Near(curve.Evaluate(0), 2);
        if (Curve.FromJson("""[{"time":0,"value":1,"mode":"BeZiEr"}]""").Keys[0].Mode != CurveMode.Bezier)
            throw new Exception("Curve modes must be case-insensitive.");
        foreach (string mode in new[] { "unknown", "9999999999999999" })
        {
            try { Curve.FromJson($$"""[{"time":0,"value":1,"mode":"{{mode}}"}]"""); }
            catch (System.Text.Json.JsonException) { continue; }
            throw new Exception("Expected invalid curve mode to fail JSON parsing.");
        }
        Near(curve.Evaluate(1), 4);
        Near(curve.Evaluate(2), 7);
        Near(curve.Derivative(2), 3);
        Near(curve.Evaluate(4), 11);
        Near(curve.Derivative(4), 0);
        Near(curve.Evaluate(-2, CurveWrap.Repeat), 11);
        Near(curve.Derivative(8, CurveWrap.PingPong), -3);
        Near(curve.Evaluate(99), 10);
        Near(curve.FindClosestTime(99), 4);
        Near(curve.FindClosestTime(3), -1);
        Curve bounce = new(new CurveKey(0, 0, CurveMode.Bezier, Out: 1), new CurveKey(1, 0, In: 1));
        Near(bounce.FindClosestTime(.5625f), .25);
        Near(bounce.Evaluate(.5f), .75);
        Near(new Curve(new CurveKey(2, 7)).Evaluate(-3, CurveWrap.Repeat), 7);
        Reject(() => new Curve(new CurveKey(0, 1), new CurveKey(0, 2)));
        Reject(() => curve.Evaluate(float.NaN));

        Path2D line = new Path2D().MoveTo(1, 2).LineTo(1, 2).LineTo(4, 2).LineTo(4, 6);
        Near(line.Length, 7);
        Near(line.GetClosestDistance(new(8, 4)), 5);
        Near(line.GetPointAtDistance(-3).X, 1);
        Near(line.GetPointAtDistance(4).Y, 3);
        Near(line.GetTangentAtDistance(3).Y, 1);
        Near(line.GetNormalAtDistance(3).X, -1);
        Near(line.Close().Length, 12);
        Near(line.GetPointAtDistance(90).Y, 2);
        line.MoveTo(9, 3);
        Near(line.Length, 0);
        Near(line.GetTangentAtDistance(0).Length(), 0);
        Near(line.GetPointAtDistance(1).X, 9);

        Path2D arc = new Path2D(.002f).MoveTo(10, 0).ArcTo(Vector2.Zero, MathF.Tau).Close();
        Near(arc.Length, 20 * Math.PI, .01);
        Near(arc.GetPointAtDistance(arc.Length / 4).Y, 10, .003);
        Near(arc.GetTangentAtDistance(0).Y, 1);
        Near(arc.GetCurvatureAtDistance(0), .1, .001);
        Path2D reverse = new Path2D(.001f).CubicTo(12, 0, -12, 0, 0, 0);
        Near(reverse.Length, 8 * Math.Sqrt(3), .01);
        Path2D json = Path2D.FromJson("""[["M",0,0],["Q",5,10,10,0],["C",10,0,10,10,0,10],["Z"]]""");
        if (!json.IsClosed || json.Flatten().Length < 6) throw new Exception("Failed to flatten JSON path.");
        Reject(() => new Path2D(0));
        Reject(() => arc.LineTo(float.NaN, 1));
        Reject(() => arc.GetPointAtDistance(float.PositiveInfinity));

        Path3D path = Path3D.FromJson("""[["M",0,0,1],["L",0,0,3],["L",0,4,3]]""");
        Near(path.GetPointAtDistance(1).Z, 2);
        Near(path.GetTangentAtDistance(5).Y, 1);
        Near(path.GetClosestDistance(new(1, 3, 3)), 5);
        Path3D cat = Path3D.CatmullRom([Vector3.Zero, Vector3.UnitX, Vector3.UnitY], true, .001f);
        Near(cat.GetPointAtDistance(cat.Length).Length(), 0);
        Near(cat.GetNormalAtDistance(.4f).Length(), 1);
        Path2D smooth = Path2D.BSpline([new(0, 0), new(1, 0), new(2, 0), new(3, 0)]);
        Near(smooth.Length, 1);
        Near(smooth.GetPointAtDistance(.5f).X, 1.5);

        float value = 0;
        Vector2 p = default;
        Vector3 q = default;
        using TweenSequence sequence = Tween.Sequence()
            .Append(Tween.Follow(arc, x => p = x, 3))
            .Join(Tween.Follow(curve, x => value = x, 3))
            .Join(Tween.Follow(path, x => q = x, 3, Ease.InQuad));
        sequence.Seek(1.5);
        Near(value, 7);
        Near(p.X, -10, .002);
        Near(q.Z, 2.5);
        sequence.Reverse();
        sequence.Update(1.5);
        Near(p.X, 10);
        Near(q.Z, 1);
    }
}
