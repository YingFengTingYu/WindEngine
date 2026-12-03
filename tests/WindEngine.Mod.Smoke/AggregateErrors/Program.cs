using System.Collections.Generic;

public static class WaveErrors
{
    private sealed class RuleError(string message) : Exception(message);
    private sealed class StageError : Exception
    {
        public int Reads;
        public override string Message => "stage-" + (++Reads);
    }
    private sealed class Batch(params Exception[] failures) : AggregateException("batch", failures)
    {
        public override string Message => "mod " + base.Message;
    }

    private sealed class RuleFailures(Exception error) : ICollection<Exception>
    {
        public string Calls = "";
        public int Count { get { Calls += "count"; return 1; } }
        public void CopyTo(Exception[] array, int index) { Calls += "/copy"; array[index] = error; }
        public IEnumerator<Exception> GetEnumerator() => throw new InvalidOperationException("Unexpected enumeration");
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public bool IsReadOnly => true;
        public bool Contains(Exception item) => ReferenceEquals(item, error);
        public void Add(Exception item) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public bool Remove(Exception item) => throw new NotSupportedException();
    }

    public static void Main() => Run();

    public static void Run()
    {
        var a = new RuleError("wave");
        var b = new ArgumentException("tile");
        var c = new Exception("score");
        Exception[] input = [a, b, a];
        var group = new AggregateException("round", input);
        input[0] = c;
        var view = group.InnerExceptions;
        Console.WriteLine("snapshot=" + (ReferenceEquals(view, group.InnerExceptions) &&
            ReferenceEquals(view[0], group.InnerException) && ReferenceEquals(view[0], a) && ReferenceEquals(view[2], a)));
        Console.WriteLine("message=" + group.Message);
        try { ((IList<Exception>)view)[1] = c; }
        catch (NotSupportedException) { Console.WriteLine("readonly=" + ReferenceEquals(view[1], b)); }
        var nested = new AggregateException("outer", new List<Exception> { group, c, new AggregateException("empty"), a });
        var flat = nested.Flatten();
        Console.WriteLine("flat=" + flat.Message);
        Console.WriteLine("order=" + (flat.InnerExceptions.Count == 5 && ReferenceEquals(flat.InnerExceptions[0], c) &&
            ReferenceEquals(flat.InnerExceptions[1], a) && ReferenceEquals(flat.InnerExceptions[2], a) &&
            ReferenceEquals(flat.InnerExceptions[3], b) && ReferenceEquals(flat.InnerExceptions[4], a)));
        int visits = 0;
        try { group.Handle(e => { visits++; return ReferenceEquals(e, a); }); }
        catch (AggregateException pending)
        {
            Console.WriteLine("unhandled=" + visits + "/" + pending.Message + "/" + ReferenceEquals(pending.InnerException, b));
        }
        group.Handle(_ => true);
        try { group.Handle(_ => throw c); }
        catch (Exception interrupted) { Console.WriteLine("predicate=" + ReferenceEquals(interrupted, c)); }
        var single = new AggregateException("one", new AggregateException("two", a));
        Console.WriteLine("base=" + (ReferenceEquals(single.GetBaseException(), a) && ReferenceEquals(nested.GetBaseException(), nested)));
        var empty = new AggregateException();
        Console.WriteLine("empty=" + (empty.InnerException == null && empty.InnerExceptions.Count == 0 && ReferenceEquals(empty.GetBaseException(), empty)));
        try { empty.Handle(null!); } catch (ArgumentNullException e) { Console.WriteLine("null-handler=" + e.ParamName); }
        try { _ = new AggregateException("x", (Exception)null!); } catch (ArgumentNullException e) { Console.WriteLine("null-inner=" + e.ParamName); }
        try { _ = new AggregateException((IEnumerable<Exception>)null!); } catch (ArgumentNullException e) { Console.WriteLine("null-sequence=" + e.ParamName); }
        try { _ = new AggregateException(new Exception[] { null! }); } catch (ArgumentException e) { Console.WriteLine("null-element=" + (e.ParamName == null)); }
        var stage = new StageError();
        var batch = new Batch(a, stage);
        Console.WriteLine("lazy=" + stage.Reads);
        Console.WriteLine("derived=" + batch.Message + "/" + stage.Reads);
        Console.WriteLine("derived-flat=" + batch.Flatten().Message);
        Console.WriteLine("nested-derived=" + new AggregateException("top", batch).Flatten().Message);
        try { throw batch; }
        catch (AggregateException caught) { Console.WriteLine("derived-catch=" + ReferenceEquals(caught, batch)); }
        var failures = new RuleFailures(a);
        var copied = new AggregateException(failures);
        Console.WriteLine("collection=" + failures.Calls + "/" + ReferenceEquals(copied.InnerException, a));
    }
}
