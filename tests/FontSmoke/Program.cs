TestApp.OpenAssets = name => FontFixture.Open(Path.GetFileName(name));
if (args is ["--preview", var path])
{
    EmojiPreview.Write(path);
    return 0;
}
try
{
    // Initialize the engine catalog through the host's asset provider before standalone Unicode queries.
    TextLayoutTests.SharedLayout();
    UnicodeTextTests.Boundaries();
    UnicodeTextTests.Bidi();
    UnicodeTextTests.BidiClasses();
    UnicodeTextTests.CanonicalEquivalence();
    OpenTypeFixtureTests.Lookups();
    OpenTypeFixtureTests.RequiredFeatures();
    OpenTypeFixtureTests.AlternateValues();
    OpenTypeFixtureTests.FeatureRanges();
    OpenTypeFixtureTests.SharedPositioning();
    OpenTypeFixtureTests.MarkLookupOrder();
    OpenTypeFixtureTests.LegacyKerning();
    FontCoverageTests.DefaultFaces();
    OpenTypeFixtureTests.VariableMetrics();
    OpenTypeFixtureTests.CoupledAxes();
    OpenTypeFixtureTests.VariableLayout();
    OpenTypeFixtureTests.VariableKerning();
    OpenTypeFixtureTests.ScriptSelection();
    OpenTypeFixtureTests.IndicScriptVersions();
    OpenTypeFixtureTests.InvalidIndicVowels();
    OpenTypeFixtureTests.LocalizedForms();
    OpenTypeFixtureTests.HangulSyllables();
    OpenTypeFixtureTests.JoiningScripts();
    OpenTypeFixtureTests.MongolianForms();
    OpenTypeFixtureTests.SyriacForms();
    OpenTypeFixtureTests.GujaratiUpstream();
    OpenTypeFixtureTests.GujaratiSyllables();
    OpenTypeFixtureTests.MalayalamUpstream();
    OpenTypeFixtureTests.MalayalamSyllables();
    OpenTypeFixtureTests.TamilSyllables();
    OpenTypeFixtureTests.TeluguSyllables();
    OpenTypeFixtureTests.KhmerSyllables();
    OpenTypeFixtureTests.GurmukhiSyllables();
    OpenTypeFixtureTests.OdiaSyllables();
    OpenTypeFixtureTests.KannadaSyllables();
    OpenTypeFixtureTests.SinhalaSyllables();
    OpenTypeFixtureTests.JavaneseSyllables();
    OpenTypeFixtureTests.BitmapStrikes();
    OpenTypeFixtureTests.TiffStrikes();
    OpenTypeFixtureTests.TiffFaxStrikes();
    OpenTypeFixtureTests.SvgGlyphs();
    OpenTypeFixtureTests.SvgPaths();
    OpenTypeFixtureTests.SvgGradients();
    OpenTypeFixtureTests.SvgClips();
    OpenTypeFixtureTests.SvgMasks();
    OpenTypeFixtureTests.SvgStrokes();
    OpenTypeFixtureTests.SvgDashes();
    OpenTypeFixtureTests.SvgRgb();
    OpenTypeFixtureTests.SvgPalettes();
    OpenTypeFixtureTests.SelectPalette();
    OpenTypeFixtureTests.SvgImages();
    OpenTypeFixtureTests.NotoHandwriting();
    OpenTypeFixtureTests.MixedPresentation();
    OpenTypeFixtureTests.SubstitutedPresentation();
    OpenTypeFixtureTests.ContextualPresentation();
    OpenTypeFixtureTests.CollectionFaces();
    OpenTypeFixtureTests.PointAttachedOutlines();
    OpenTypeFixtureTests.PhantomPointAttachments();
    TextLayoutTests.BundledDictionaries();
    TextLayoutTests.RetainedDrawing();
    TextLayoutTests.ContextualFitting();
    TextLayoutTests.LigatureFitting();
    TextLayoutTests.BoundedEllipsis();
    TextLayoutTests.NaturalDrawing();
    FontRenderingContractTests.WidgetDrawing();
    FontShapingTests.Shape();
    FontShapingTests.Family();
    FontShapingTests.Variations();
    FontShapingTests.Emoji();
    FontShapingTests.EmojiCoverage();
    FontShapingTests.Vertical();
    Console.WriteLine("PASS managed font conformance, shaping, editing, variations, color and vertical rendering.");
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    return 1;
}
return 0;
