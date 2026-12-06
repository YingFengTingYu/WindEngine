using System.Reflection;
using System.Reflection.Emit;

public static partial class ReflectionEmitCases
{
    public static int Award(int points, int multiplier) => points * multiplier;

    public class Score
    {
        public virtual int Add(int value) => value;
    }

    public sealed class BonusScore : Score
    {
        public override int Add(int value) => value + 12;
    }

    public static void ManagedIndirectCall()
    {
        Type[] parameters = [typeof(int), typeof(int)];
        var award = new DynamicMethod("AwardIndirect", typeof(int), parameters);
        var il = award.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldftn, typeof(ReflectionEmitCases).GetMethod(nameof(Award))!);
        il.EmitCalli(OpCodes.Calli, CallingConventions.Standard, typeof(int), parameters, null);
        il.Emit(OpCodes.Ret);
        var multiply = award.CreateDelegate<Func<int, int, int>>();

        var add = new DynamicMethod("VirtualIndirect", typeof(int), [typeof(Score), typeof(int)]);
        il = add.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldvirtftn, typeof(Score).GetMethod(nameof(Score.Add))!);
        il.EmitCalli(OpCodes.Calli, CallingConventions.Standard | CallingConventions.HasThis,
            typeof(int), [typeof(int)], null);
        il.Emit(OpCodes.Ret);
        var apply = add.CreateDelegate<Func<Score, int, int>>();
        Console.WriteLine($"static={multiply(15, 5)} base={apply(new Score(), 8)} override={apply(new BonusScore(), 8)}");
    }
}
