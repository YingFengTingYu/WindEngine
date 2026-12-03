#:property TargetFramework=net10.0
#:property PublishAot=false
using System.Reflection;
using System.Text.Json;

// Run the same DLL bytes that will be delivered to the published player.
if (args.Length == 3 && IntPtr.Size * 8 != int.Parse(args[2]))
{
    throw new InvalidOperationException($"Expected a {args[2]}-bit CLR reference process.");
}

var fixture = Assembly.Load(File.ReadAllBytes(args[0]));
var evaluate = fixture.GetType("VmSemantics.DifferentialCases", throwOnError: true)!
    .GetMethod("Evaluate")!.CreateDelegate<Func<int, int>>();
var plan = fixture.GetType("VmSemantics.DifferentialPlan", throwOnError: true)!.GetProperty("Stateless")!;
var cases = ((Array)plan.GetValue(null)!).Cast<Enum>().Select(test =>
{
    int id = Convert.ToInt32(test);
    return new { id, name = test.ToString(), expected = evaluate(id) };
});
File.WriteAllText(args[1], JsonSerializer.Serialize(cases));
