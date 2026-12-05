TestApp.OpenAssets = name => FontFixture.Open(Path.GetFileName(name));
if (args is ["--preview", var path])
{
    EmojiPreview.Write(path);
    return;
}
UnicodeTextTests.Boundaries();
UnicodeTextTests.Bidi();
TextLayoutTests.SharedLayout();
FontShapingTests.Shape();
FontShapingTests.Family();
FontShapingTests.Variations();
FontShapingTests.Emoji();
FontShapingTests.EmojiCoverage();
FontShapingTests.Vertical();
Console.WriteLine("PASS managed font conformance, shaping, editing, variations, color and vertical rendering.");
