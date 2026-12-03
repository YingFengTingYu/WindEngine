using System.IO;
using System.Text;

namespace VmSemantics
{
    // The differential runner registers only this callback in a copy of the guest DLL.
    public static class PackageFileSystemCases
    {
        public static int Evaluate(int step)
        {
            string path = Path.Combine(Path.GetTempPath(), "session.txt");
            switch (step)
            {
                case 0:
                    return Directory.GetCurrentDirectory() == "/package" &&
                        Path.GetFullPath("assets/./icons/../message.txt") == "/package/assets/message.txt" &&
                        Directory.Exists("assets") && File.ReadAllText("assets/message.txt") == "冬青" &&
                        !File.Exists("VmSemantics.dll") && !File.Exists("ASSETS/message.txt") ? 1 : 0;
                case 1:
                    File.WriteAllText(path, "薄荷🌿");
                    return File.ReadAllText(path) == "薄荷🌿" && File.ReadAllBytes(path).Length == 10 ? 1 : 0;
                case 2: return File.Exists(path) ? 1 : 0;
                case 3: File.WriteAllText("assets/message.txt", "overwrite"); return 0;
                case 4: File.Delete("assets/message.txt"); return 0;
                case 5: File.ReadAllBytes("../../outside"); return 0;
                case 6: File.WriteAllText("/tmp/../package/assets/message.txt", "overwrite"); return 0;
                case 7:
                    return !File.Exists(@"C:\outside.txt") && !File.Exists("//server/share/outside.txt") &&
                        !File.Exists("/outside.txt") && !File.Exists("/tmp/../../outside.txt") ? 1 : 0;
                case 8:
                    File.Delete(path);
                    return File.Exists(path) ? 0 : 1;
                case 9:
                    Directory.SetCurrentDirectory("assets");
                    return File.ReadAllText("message.txt", Encoding.UTF8) == "冬青" ? 1 : 0;
                case 10:
                    var data = new byte[] { 9, 8 };
                    File.WriteAllBytes(path, data);
                    data[0] = 1;
                    var copy = File.ReadAllBytes(path);
                    copy[1] = 2;
                    byte[] saved = File.ReadAllBytes(path);
                    return saved[0] == 9 && saved[1] == 8 ? 1 : 0;
                case 11: File.WriteAllText(@"C:\outside.txt", "outside"); return 0;
                default: throw new ArgumentOutOfRangeException(nameof(step));
            }
        }
    }
}
