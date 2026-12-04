using System.Reflection;

public static class MethodBodies
{
    public static void Main(string[] args) => typeof(MethodBodies).GetMethod(args[0])!.Invoke(null, null);

    public static void IlSnapshot()
    {
        var method = typeof(MethodBodies).GetMethod(nameof(Award))!;
        var body = method.GetMethodBody()!;
        var bytes = body.GetILAsByteArray()!;
        byte original = bytes[0];
        bytes[0] ^= 0xff;
        var repeated = body.GetILAsByteArray()!;
        var next = method.GetMethodBody()!;
        Console.WriteLine(body.GetType().FullName);
        Console.WriteLine(ReferenceEquals(bytes, repeated));
        Console.WriteLine(repeated[0] == bytes[0]);
        Console.WriteLine(ReferenceEquals(body, next));
        Console.WriteLine(next.GetILAsByteArray()![0] == original);
        Console.WriteLine(Award(4));
        Console.WriteLine(method.Invoke(null, [4]));
        Console.WriteLine(body.LocalSignatureMetadataToken);
        Console.WriteLine(body.MaxStackSize);
        Console.WriteLine(body.InitLocals);
    }

    public static void LocalDescriptors()
    {
        var method = typeof(Rewards<int>).GetMethod(nameof(Rewards<int>.Choose))!.MakeGenericMethod(typeof(string));
        var body = method.GetMethodBody()!;
        var first = body.LocalVariables;
        var again = body.LocalVariables;
        var separate = method.GetMethodBody()!.LocalVariables;
        Console.WriteLine(ReferenceEquals(first, again));
        Console.WriteLine(first.IsReadOnly);
        Console.WriteLine(first is System.Collections.ObjectModel.ReadOnlyCollection<LocalVariableInfo>);
        Console.WriteLine(ReferenceEquals(((System.Collections.ICollection)first).SyncRoot, ((System.Collections.ICollection)again).SyncRoot));
        Console.WriteLine(((System.Collections.ICollection)first).SyncRoot.GetType().FullName);
        var copy = new LocalVariableInfo[first.Count + 1];
        first.CopyTo(copy, 1);
        foreach (var local in first)
        {
            Console.WriteLine($"{local.LocalIndex}/{local.LocalType}/{local.IsPinned}");
            Console.WriteLine(ReferenceEquals(local, again[local.LocalIndex]));
            Console.WriteLine(ReferenceEquals(local, separate[local.LocalIndex]));
            Console.WriteLine(ReferenceEquals(local, copy[local.LocalIndex + 1]));
            Console.WriteLine(first.IndexOf(local));
            Console.WriteLine(first.Contains(separate[local.LocalIndex]));
        }
        var signature = method.Module.ResolveSignature(body.LocalSignatureMetadataToken);
        Console.WriteLine(signature[0]);
        Console.WriteLine(signature[1] == first.Count);
    }

    public static void EmptyDescriptors()
    {
        var method = typeof(MethodBodies).GetMethod(nameof(Award))!;
        var body = method.GetMethodBody()!;
        var next = method.GetMethodBody()!;
        Console.WriteLine(ReferenceEquals(body.LocalVariables, body.LocalVariables));
        Console.WriteLine(ReferenceEquals(body.LocalVariables, next.LocalVariables));
        Console.WriteLine(ReferenceEquals(body.ExceptionHandlingClauses, body.ExceptionHandlingClauses));
        Console.WriteLine(ReferenceEquals(body.ExceptionHandlingClauses, next.ExceptionHandlingClauses));
        Console.WriteLine(ReferenceEquals(body.LocalVariables, Array.AsReadOnly(Array.Empty<LocalVariableInfo>())));
        Console.WriteLine(ReferenceEquals(body.ExceptionHandlingClauses, Array.AsReadOnly(Array.Empty<ExceptionHandlingClause>())));
    }

    public static void ClauseDescriptors()
    {
        var method = typeof(MethodBodies).GetMethod(nameof(Apply))!;
        var body = method.GetMethodBody()!;
        var first = body.ExceptionHandlingClauses;
        var again = body.ExceptionHandlingClauses;
        var separate = method.GetMethodBody()!.ExceptionHandlingClauses;
        Console.WriteLine(ReferenceEquals(first, again));
        Console.WriteLine(first.IsReadOnly);
        Console.WriteLine(first is System.Collections.ObjectModel.ReadOnlyCollection<ExceptionHandlingClause>);
        Console.WriteLine(((System.Collections.ICollection)first).SyncRoot.GetType().FullName);
        for (int i = 0; i < first.Count; i++)
        {
            var clause = first[i];
            Console.WriteLine(ReferenceEquals(clause, again[i]));
            Console.WriteLine(ReferenceEquals(clause, separate[i]));
            Console.WriteLine(first.Contains(separate[i]));
            Console.WriteLine($"{(int)clause.Flags}/{clause.TryOffset}/{clause.TryLength}/{clause.HandlerOffset}/{clause.HandlerLength}");
            try { Console.WriteLine(clause.FilterOffset); }
            catch (InvalidOperationException) { Console.WriteLine("no filter"); }
            try { Console.WriteLine(clause.CatchType); }
            catch (InvalidOperationException) { Console.WriteLine("no catch"); }
        }
    }

    public static void DescriptorArrays()
    {
        var method = typeof(Rewards<int>).GetMethod(nameof(Rewards<int>.Choose))!.MakeGenericMethod(typeof(string));
        var body = method.GetMethodBody()!;
        var locals = body.LocalVariables;
        var array = (LocalVariableInfo[])((System.Collections.ICollection)locals).SyncRoot;
        array[0] = locals[1];
        Console.WriteLine(body.LocalVariables[0].LocalIndex);
        Console.WriteLine(method.GetMethodBody()!.LocalVariables[0].LocalIndex);
        Console.WriteLine(array[0].GetType().BaseType == typeof(LocalVariableInfo));

        var open = typeof(Rewards<>).GetMethod(nameof(Rewards<int>.Choose))!;
        foreach (var local in open.GetMethodBody()!.LocalVariables)
        {
            if (local.LocalType.IsGenericParameter)
            {
                Console.WriteLine($"{local.LocalType.Name}/{local.LocalType.DeclaringMethod == open}");
            }
        }
    }

    public static void BodyAvailability()
    {
        var type = typeof(Rule);
        Console.WriteLine(type.GetMethod(nameof(Rule.Score))!.GetMethodBody() == null);
        Console.WriteLine(type.TypeInitializer!.GetMethodBody()!.GetILAsByteArray()!.Length > 0);
        Console.WriteLine(typeof(RuleImpl).GetMethod(nameof(Rule.Score))!.GetMethodBody() != null);
        Console.WriteLine(typeof(RuleImpl).GetConstructor(Type.EmptyTypes)!.GetMethodBody() != null);
        Console.WriteLine(typeof(RuleImpl).TypeInitializer == null);
        Console.WriteLine(typeof(Rule[]).TypeInitializer == null);
    }

    public static int Award(int coins) => coins + 3;

    public abstract class Rule
    {
        public static int Bonus = 7;
        public abstract int Score();
    }

    public sealed class RuleImpl : Rule
    {
        public override int Score() => Bonus;
    }

    public static int Apply(int coins)
    {
        try { return 10 / coins; }
        catch (Exception) when (coins == 0) { return 0; }
        catch (ArithmeticException) { return -1; }
        finally { GC.KeepAlive(coins); }
    }

    public static class Rewards<T>
    {
        public static unsafe int Choose<U>(T reward, U tier, byte[] scores)
        {
            T localReward = reward;
            U localTier = tier;
            Keep(ref localReward);
            Keep(ref localTier);
            fixed (byte* score = scores) { return *score; }
        }

        private static void Keep<V>(ref V value) { }
    }
}
