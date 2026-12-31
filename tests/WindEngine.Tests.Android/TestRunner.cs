using global::Android.App;
using global::Android.OS;
using System.Text;

namespace WindEngine.Tests.Android;

[Instrumentation(Name = "org.windengine.tests.android.TestRunner", TargetPackage = "org.windengine.tests.android")]
public sealed class TestRunner : Instrumentation
{
    public override void OnCreate(Bundle arguments)
    {
        base.OnCreate(arguments);
        Start();
    }

    public override void OnStart()
    {
        base.OnStart();
        var report = new StringBuilder().AppendLine();
        int passed = 0;
        int failed = 0;

        Run("Keyboard flags and secure editor overrides", AndroidImeTests.KeyboardOptions);
        Run("Multiline paste followed immediately by another paste", AndroidImeTests.QueuedMultilinePastes);
        Run("Repeated pastes, selection echoes and composing batches", AndroidImeTests.RepeatedPaste);
        Run("Reopen committed words in their original range", AndroidImeTests.ReopenCommittedWord);
        Run("Composing Enter waits for the IME commit", AndroidImeTests.ComposingEnterLetsImeFinishItsOwnWord);
        Run("Rounded corners follow the physical short edges", AndroidSafeAreaTests.RoundedCorners);
        Run("System insets and corner arcs use window coordinates", AndroidSafeAreaTests.WindowInsets);
        Run("IME coverage excludes stable bars and space already removed from the view", AndroidSafeAreaTests.KeyboardCoverage);

        report.AppendLine($"{passed} passed, {failed} failed.");
        using var results = new Bundle();
        results.PutString("stream", report.ToString());
        Finish(failed == 0 ? Result.Ok : Result.Canceled, results);

        void Run(string name, Action test)
        {
            try
            {
                test();
                report.AppendLine($"PASS {name}");
                passed++;
            }
            catch (Exception error)
            {
                report.AppendLine($"FAIL {name}").AppendLine(error.ToString());
                failed++;
            }
        }
    }
}
