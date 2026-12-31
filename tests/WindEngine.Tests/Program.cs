using WindEngine.Animation.Spine;
using WindEngine.Resources.Loaders;
using WindEngine.IO;
using WindEngine.App;
using WindEngine.Audio;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Playback;
using WindEngine.Audio.Decoding;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Buffers.Binary;
using System.Text;
using WindEngine;
using WindEngine.Build;
using WindEngine.Fonts;
using WindEngine.Resources;

if (args is [.., "--hardware"])
{
    TestGraphics.UseHardware = true;
    args = args[..^1];
}

int passed = 0;
void RunRuntimeChecks()
{
    Run("Graphics backend selection and failure boundaries", GraphicsBackendSelectionTests.Run);
    Run("User file lookup, deletion and enumeration", GameStorageTests.FileOperations);
    Run("Save validation, backup, repair and failed writes", GameStorageTests.SaveRecovery);
    Run("Lease group sharing, async ownership and cancellation", ResourcePreparationTests.LeaseGroups);
    Run("Resource pressure, background suspension and recovery", ResourcePreparationTests.MemoryPressure);
    Run("Tween sampling, control, callbacks and player", PlaybackDiagnosticsTests.Playback);
    Run("Keyframe curves, distance paths and tween playback", CurvePathTests.Run);
    Run("Temporary target reuse, lifetime and budgets", PlaybackDiagnosticsTests.Pool);
    Run("Frame history, resource diffs, overlay and export", PlaybackDiagnosticsTests.Diagnostics);
    Run("Download plan, pause, interrupted Range resume and retry", () => DownloadPlanTests.Run().GetAwaiter().GetResult());
}
void RunInteractiveChecks()
{
    Run("Interactive bank compilation, dependencies and validation", AudioBankTests.Validation);
    Run("Interactive async load, cancellation and owner shutdown", AudioBankTests.AsyncLoad);
    Run("Interactive sample clock and deferred music notifications", AudioBankTests.MusicClock);
    Run("Bounded score streaming, PCM continuity and cancellation", MusicStreamingChecks.Run);
    Run("Retarget a prepared score one sample before exit", AudioBankTests.PreparedSwitchAtExit);
    Run("Deferred worker score lifetime and non-blocking disposal", AudioBankTests.WorkerScore);
    Run("Named scores, layer automation, duck ramps and solo buses", AudioBankTests.NamedMusic);
    Run("Interactive bank independent tracker playheads", AudioBankTests.Tracker);
    Run("Deferred media, PCM eviction, bank draining and buffered streaming", AudioBankTests.Deferred);
    Run("Cross-bank layered voices, object and parent bus budgets", AudioBankTests.Budgets);
    Run("Interactive events, spatial mixing, snapshots and resource lifetime", AudioBankTests.Playback);
    Run("Voice priority and instance reclamation", AudioBankTests.Voices);
    Run("Audio object parameter isolation and automation", AudioParameterScopeChecks.Run);
    Run("Music envelopes, trims and filtering", MusicAutomationChecks.Run);
    Run("Music entry points, transitions, cancellation and pause", MusicEntryChecks.Run);
    Run("Synchronized stingers and lookahead", MusicStingerChecks.Run);
    Run("Object and global music triggers", MusicTriggerScopeChecks.Run);
}
if (args is ["--interactive"])
{
    RunInteractiveChecks();
    return;
}
if (args is ["--runtime"])
{
    RunRuntimeChecks();
    return;
}
if (args is ["--variants"])
{
    Run("Localized, quality and density resource variants", ResourceVariantTests.Run);
    return;
}
if (args is ["--capabilities"])
{
    Run("Graphics capability profiles and upload fallbacks", BrowserTextureTests.Capabilities);
    Run("Dynamic GPU memory estimates, overrides and fallback", BrowserTextureTests.DynamicBudgets);
    Run("Texture budget, restoration and eviction safety", BrowserTextureTests.MemoryBudget);
    return;
}
if (args is ["--asset-lifetime"])
{
    RunAssetLifetime();
    return;
}
if (args is ["--input"])
{
    RunInputChecks();
    return;
}
if (args is ["--app"])
{
    RunApplicationChecks();
    return;
}
if (args is ["--video"])
{
    RunVideoChecks();
    return;
}
if (args is ["--ogg-seek-worker"])
{
    OggSeekTests.Worker();
    return;
}
if (args is ["--audio"])
{
    RunAudioChecks();
    AudioLifetime();
    MusicLifetime();
    Mp3MusicTests.BundlePlayback();
    TrackerMusicTests.SharedPlayback();
    TrackerMusicTests.BundlePlayback();
    SpatialMediaTests.Audio();
    await SpatialMediaTests.Capture();
    Console.WriteLine("PASS audio");
    return;
}
if (args is ["--ui-profile"])
{
    UiLayoutTests.Profile();
    return;
}
if (args is ["--ui-layout"])
{
    RunUiLayout();
    return;
}
if (args is ["--font-profile"])
{
    FontPipelineTests.Profile();
    return;
}
if (args is ["--graphics-2d"])
{
    RunGraphics2D();
    return;
}
if (args is ["--ui-routing"])
{
    RunUiRouting();
    UiFocusTests.InvalidFocus();
    UiBasicControlTests.NestedScrollDragging();
    UiBasicControlTests.DragDrop();
    NewUiTests.PopupActions();
    UiEditingTests.EditMenuFollowsInputOnTheSameDevice();
    Console.WriteLine("PASS UI routing");
    return;
}
if (args is ["--spine-binary-endian"])
{
    Run("Spine binary floats preserve big-endian values", SpineBinaryEndianTests.Run);
    return;
}
if (args is ["--metal-shaders"] or ["--metal-shaders", _])
{
    Run("Metal shader variants respect MSL and author limits", () => MetalShaderTests.Compile(args.ElementAtOrDefault(1)));
    return;
}
if (args is ["--shaders"])
{
    RunShaderChecks();
    return;
}
void RunShaderChecks()
{
    Run("Metal shader variants respect MSL and author limits", MetalShaderTests.Compile);
    Run("Spine shaders use optional RenderEffect resources", SpineShader);
    Run("WindFX unchanged parameters preserve batches and validate textures", EffectBatchTests.Parameters);
    Run("Spine two-color slots share single passes and preserve multi-pass order", EffectBatchTests.SpineSlots);
    Run("WindFX integer parameters retain native constant-buffer bits", IntegerEffectConstants);
    Run("WindFX attachment fallback is scoped to one run", EffectTargetFallback);
    Run("WebGL WindFX sharing, fallback and deferred release", () => BrowserTextureTests.EffectPrograms(false));
    Run("WebGPU WindFX sharing, fallback and deferred release", () => BrowserTextureTests.EffectPrograms(true));
    Run("GXM USSE vector operations, sampling and register bounds", GxmEncodingTests.Instructions);
    Run("GXM USSE signed branch displacements", GxmEncodingTests.Branches);
    Run("Managed shader backends share SPIR-V control flow and vector allocation", ShaderCompilerTests.SharedPipeline);
    Run("D3D9 SM2/3 bytecode and validation", ShaderCompilerTests.Bytecode);
    Run("Shader constant folding, register compaction and precision", ShaderCompilerTests.Optimizations);
    Run("D3D9 sprite vertex fetch components", ShaderCompilerTests.VertexFetch);
    Run("Undefined SPIR-V components and null vectors", ShaderCompilerTests.UndefinedLanes);
    Run("Partial vector roots and full-vector consumers", ShaderCompilerTests.ProjectedRoots);
    Run("Vector quotient and remainder across two shuffle sources", ShaderCompilerTests.ProjectedDivision);
    Run("Independent and dependent shader trigonometric expressions", ShaderCompilerTests.VectorMath);
    Run("Shader remainder signs and approximate reciprocals", ShaderCompilerTests.RemainderBoundaries);
    Run("SM2 source swizzles and per-instruction read limits", ShaderCompilerTests.ShaderModel2Operands);
    Run("D3D9 SM2 dependent texture reads and previous register writes", ShaderCompilerTests.TextureDependencies);
    Run("D3D9 implicit texture gradients and dynamic branches", ShaderCompilerTests.TextureGradients);
    Run("D3D9 register pressure during MAD contraction", ShaderCompilerTests.RegisterPressure);
    Run("GXM secondary register pressure and primary fallback", ShaderCompilerTests.SecondaryRegisters);
    Run("Shader early returns and explicit dynamic branching", ShaderCompilerTests.ReturnSelection);
    Run("Shader loops, phi inputs and malformed control flow", ShaderCompilerTests.ControlFlowAndDiagnostics);
    if (OperatingSystem.IsWindows() && Environment.Is64BitProcess)
        Run("SDL GPU offline graphics and compute variants", SdlGpuShaderTests.Compile);
}
if (args is ["--windfx-hash"])
{
    Run("WindFX source hashes preserve their little-endian encoding", WindFxSourceHashTests.Run);
    return;
}
if (args is ["--asset-readback-endian"])
{
    Run("RGBA asset readback preserves packed pixel values", AssetReadbackEndianTests.Run);
    return;
}
if (args is ["--basis-transcode-matrix"])
{
    Run("Basis GPU target matrix", AssetBasisMatrixTests.Run);
    return;
}
if (args is ["--resource-build"])
{
    Run("Resource profiles, overrides, sizing and persistent cache", ResourceBuildTests.Profiles);
    Run("Content addressed bundles", AssetBundleTests.RoundTrip);
    return;
}
if (args is ["--asset-texture-codecs"])
{
    Run("Texture blocks match fixed RGBA bytes and reject invalid layouts", TextureDecoderTests.Run);
    Run("Asset textures decode and directly transcode without a runtime codec package", AssetTextureTests.Codecs);
    return;
}
if (args is ["--packed-texture-endian"])
{
    Run("Packed texture bytes stay little-endian across architectures", PackedTextureEndianTests.Run);
    return;
}
if (args is ["--wav-endian"])
{
    Run("RIFF float PCM keeps the same samples on either byte order", WavEndianTests.FloatPcm);
    return;
}
if (args is ["--ogg-endian"])
{
    Run("Ogg page fields decode consistently on either byte order", OggEndianTests.Run);
    return;
}
if (args is ["--frame-resolution"])
{
    Run("Native editor geometry follows virtual keyboard avoidance", UiEditingTests.NativeCaretFollowsKeyboardAvoidance);
    Run("Whole-frame resolution preserves draw, touch, safe-area and IME coordinates", FrameResolutionTests.Run);
    Run("Queued pointers retain the viewport at sample time", FrameResolutionTests.QueuedPointers);
    return;
}
if (args is ["--screen-scale"])
{
    Run("Screen scaling shares scene, UI and input geometry", ScreenScaleTests.Run);
    return;
}

RunUiLayout();
void RunUiLayout()
{
    Run("Stable stacking agrees with device rendering and hit testing", UiBasicControlTests.PaintOrder);
    Run("Shared constraints, reparenting and cycle rejection", UiLayoutTests.SharedConstraints);
    Run("Reentrant updates and changes during layout settle or fail deterministically", UiLayoutTests.DuringLayout);
    Run("Responsive content settles when parents assign a different slot", UiLayoutTests.AssignedSlots);
    Run("Android rounded corners reserve only the physical short edges", AndroidSafeAreaTests.RoundedCorners);
    Run("Android system insets and corner arcs use window coordinates", AndroidSafeAreaTests.WindowInsets);
    Run("Android corner rotation updates scaled safe-area menus", UiSafeAreaTests.AndroidCornerRotation);
    Run("Safe-area menus settle at the inset size on load, insertion and resize", UiSafeAreaTests.ResponsiveMenu);
    Run("Nested safe areas account for scaled pivots, ignored edges and moving hosts", UiSafeAreaTests.NestedTransforms);
    Run("Safe-area constraints follow scrolling content", UiSafeAreaTests.ScrolledContent);
    Run("Font versions, visibility and content invalidate only dependent paths", UiLayoutTests.FontDependencies);
    Run("Scaled pivots, nested clipping and host geometry agree", UiLayoutTests.Geometry);
    Run("Virtual rows track slot constraints across resize and reentrant binding", UiLayoutTests.VirtualRows);
    Run("Incremental layout respects constraints and clean siblings", UiLayoutTests.Incremental);
    Run("Wrap and stack panels respond to child moves and live constraints", UiLayoutTests.PanelChanges);
}

Run("OpenType languages load from the installed font bundle with no assembly fallback", FontFixture.EngineLanguageTable);
Run("Custom fonts and standalone drawing keep independent dictionaries on one renderer", FontPipelineTests.TextOwnership);
Run("Resident fonts retire the original generation even during reentrant reload", FontPipelineTests.ResidentGeneration);
Run("Retained glyphs survive metric, run and atlas eviction on both axes", FontPipelineTests.RetainedEviction);
Run("Script feature settings and measurement runs stay isolated", FontPipelineTests.RunIsolation);
Run("Concurrent layout hits keep caret maps paired with the original constraint", FontPipelineTests.ConcurrentLayouts);
Run("Culture, scale and atlas changes preserve retained layered text in a borrowed target", FontPipelineTests.RetainedPaint);
Run("Basis GPU target matrix", AssetBasisMatrixTests.Run);
Run("Unicode 18 grapheme, word and line breaking conformance", UnicodeTextTests.Boundaries);
Run("Engine text data shares the default font bundle and loads dictionaries on demand", TextLayoutTests.BundledDictionaries);
Run("CJK vertical metrics, punctuation and sideways Latin", FontShapingTests.Vertical);
Run("Imported CJK upright context preserves outlines and editing geometry", FontShapingTests.UprightContext);
Run("Imported TrueType, CFF and CFF2 ligature carets preserve editing geometry on both axes", FontShapingTests.LigatureCarets);
Run("CFF2 VVAR adjusts each glyph's vertical origin and column geometry", FontShapingTests.Cff2VariableVerticalOrigins);
Run("Upright OpenType positioning preserves vertical advances, attachments and column geometry", FontShapingTests.UprightPositioning);
Run("Upright OpenType cursive joins preserve column advances and editing geometry", FontShapingTests.UprightCursive);
Run("Horizontal OpenType cursive joins follow both directions and preserve editing geometry", FontShapingTests.HorizontalCursive);
Run("Explicit variation selectors preserve the mapped source character and editing cell", FontShapingTests.VariationSelectorSource);
Run("Font fallback honors default and non-default Unicode variation sequences", FontShapingTests.VariationSelectorFallback);
Run("Vertical cursive joins align embedded bitmap pixels and editing geometry", FontShapingTests.UprightBitmapCursive);
Run("Contextual vertical punctuation uses the selected font alternate", FontShapingTests.ContextualVerticalPunctuation);
Run("Color emoji sequences and text presentation", FontShapingTests.Emoji);
Run("Noto Color Emoji renders every Emoji 18.0 sequence", FontShapingTests.EmojiCoverage);
Run("TrueType variations change real outlines and advances", FontShapingTests.Variations);
Run("Static font family matching", FontShapingTests.Family);
Run("Contextual shaping, script fallback and visual editing", FontShapingTests.Shape);
Run("Unicode 18 bidirectional conformance", UnicodeTextTests.Bidi);
Run("Unicode 18 bidirectional class combinations in all paragraph directions", UnicodeTextTests.BidiClasses);
Run("Unicode 18 canonical equivalents preserve their rendering and source boundaries", UnicodeTextTests.CanonicalEquivalence);
Run("Adobe OpenType cmap, GSUB and GPOS fixtures", OpenTypeFixtureTests.Lookups);
Run("Language system required features run before optional consumers", OpenTypeFixtureTests.RequiredFeatures);
Run("Numeric OpenType features choose alternate outlines and preserve source geometry", OpenTypeFixtureTests.AlternateValues);
Run("Scoped OpenType features retain UTF-16 ranges through drawing, wrapping and hit tests", OpenTypeFixtureTests.FeatureRanges);
Run("Shared positioning lookups run once in font order", OpenTypeFixtureTests.SharedPositioning);
Run("Attached and stacked marks preserve cross-stream placement at lookup time", OpenTypeFixtureTests.MarkLookupOrder);
Run("OpenType marks attach across uncovered multiple-substitution continuations", OpenTypeFixtureTests.ExpandedMarkAttachment);
Run("Legacy kerning uses its own horizontal subtables and honors feature selection", OpenTypeFixtureTests.LegacyKerning);
Run("Legacy vertical kerning aligns drawn glyphs, column fitting and editing", OpenTypeFixtureTests.VerticalLegacyKerning);
Run("Bundled font maps match the entire Unicode 18 coverage report", FontCoverageTests.DefaultFaces);
Run("Global variable metrics match independent static Noto instances", OpenTypeFixtureTests.VariableMetrics);
Run("Coupled variation axes affect outlines and advances at the same location", OpenTypeFixtureTests.CoupledAxes);
Run("Imported variable layout selects GSUB and GPOS at inclusive axis boundaries", OpenTypeFixtureTests.VariableLayout);
Run("Roboto kerning tracks the selected variable weight", OpenTypeFixtureTests.VariableKerning);
Run("Mixed script runs select their own OpenType layout features", OpenTypeFixtureTests.ScriptSelection);
Run("Language-specific forms honor BCP 47 regions, extensions and registered alternatives", OpenTypeFixtureTests.LocalizedForms);
Run("Hangul syllables select leading, vowel and trailing jamo forms", OpenTypeFixtureTests.HangulSyllables);
Run("Adlam and Phags-pa joining match independent glyphs and positions", OpenTypeFixtureTests.JoiningScripts);
Run("Mongolian variation selectors and joining match upstream glyphs and positions", OpenTypeFixtureTests.MongolianForms);
Run("Syriac Alaph selects its medial and final forms across marks and joiners", OpenTypeFixtureTests.SyriacForms);
Run("Gujarati Indic and USE shaping match upstream glyphs and editing geometry", OpenTypeFixtureTests.GujaratiUpstream);
Run("Noto Sans Gujarati conjuncts, joiners, and vowel marks match independent glyphs and positions", OpenTypeFixtureTests.GujaratiSyllables);
Run("Malayalam dot reph, pre-base forms and legacy conjuncts match upstream glyphs and editing geometry", OpenTypeFixtureTests.MalayalamUpstream);
Run("Noto Sans Malayalam words, chillus and split vowels match independent glyphs and positions", OpenTypeFixtureTests.MalayalamSyllables);
Run("Tamil syllables reorder split vowels and their attached Grantha marks", OpenTypeFixtureTests.TamilSyllables);
Run("Telugu syllables, subscript forms and editing geometry match upstream glyphs and positions", OpenTypeFixtureTests.TeluguSyllables);
Run("Khmer syllables, subscripts and split vowels match upstream glyphs and positions", OpenTypeFixtureTests.KhmerSyllables);
Run("Gurmukhi syllables, below-base forms and positioned marks match upstream glyphs and positions", OpenTypeFixtureTests.GurmukhiSyllables);
Run("Odia split vowels, reph and joiner behavior match independent glyphs and positions", OpenTypeFixtureTests.OdiaSyllables);
Run("Kannada syllables, split vowels and reph match upstream glyphs and positions", OpenTypeFixtureTests.KannadaSyllables);
Run("USE vowel constraints preserve glyph placement and source editing stops", OpenTypeFixtureTests.InvalidIndicVowels);
Run("Color fallback verifies the same substituted glyphs that retained layout draws", OpenTypeFixtureTests.SubstitutedPresentation);
Run("Contextual presentation matches retained pixels and editing geometry across graphemes", OpenTypeFixtureTests.ContextualPresentation);
Run("Indic font script versions choose substitutions, positioning and mark advances independently", OpenTypeFixtureTests.IndicScriptVersions);
Run("Sinhala conjuncts, split vowels and editing geometry match upstream glyphs and positions", OpenTypeFixtureTests.SinhalaSyllables);
Run("Javanese pasangan, vowel reordering and editing geometry match independent glyphs and positions", OpenTypeFixtureTests.JavaneseSyllables);
Run("Balinese conjuncts, split vowels and editing geometry match independent glyphs and positions", OpenTypeFixtureTests.BalineseSyllables);
Run("Sundanese subjoined letters, pre-base vowels and broken clusters match HarfBuzz and preserve editing geometry", OpenTypeFixtureTests.SundaneseSyllables);
Run("Tibetan stacks, Dzongkha vowel order and join controls match HarfBuzz and preserve editing geometry", OpenTypeFixtureTests.TibetanSyllables);
Run("Grantha conjuncts, split vowels and broken clusters match HarfBuzz and preserve editing geometry", OpenTypeFixtureTests.GranthaSyllables);
Run("Chakma virama stacks, vowels and broken clusters match HarfBuzz and preserve editing geometry", OpenTypeFixtureTests.ChakmaSyllables);
Run("Tai Tham sakot and tone marks match HarfBuzz and preserve editing geometry", OpenTypeFixtureTests.TaiThamSyllables);
Run("Tai Tham USE matches Payap and Lamphun glyphs, positions and editing geometry", OpenTypeFixtureTests.TaiThamUseSyllables);
Run("Imported EBDT and EBLC strikes preserve tint, pixels and editing geometry", EmbeddedBitmapTests.Strikes);
Run("Raw CBLC and CBDT color bitmaps preserve pixels and horizontal and vertical geometry", RawColorBitmapTests.Strikes);
Run("CBDT PNG strikes share direction-specific pixels, advances and editing geometry", RawColorBitmapTests.VerticalPng);
Run("EBSC scales substituted bitmap pixels and line geometry", EmbeddedBitmapTests.Scaling);
Run("Imported sbix PNG and JPEG strikes retain color, geometry and outline fallback", OpenTypeFixtureTests.BitmapStrikes);
Run("TIFF sbix strikes match independent PNG pixels across compressions, samples and orientations", OpenTypeFixtureTests.TiffStrikes);
Run("CCITT TIFF sbix strikes match independent pixels and preserve outline fallback for damaged data", OpenTypeFixtureTests.TiffFaxStrikes);
Run("Imported SVG glyphs honor baselines, document ranges and foreground colors", OpenTypeFixtureTests.SvgGlyphs);
Run("SVG paths reproduce the independent COLR version of fifteen emoji glyphs", OpenTypeFixtureTests.SvgPaths);
Run("Nine SVG gradients match independent browser raster references", OpenTypeFixtureTests.SvgGradients);
Run("SVG clipping geometry, references and bounding boxes match browser pixels", OpenTypeFixtureTests.SvgClips);
Run("SVG alpha, luminance and CSS mask layers match browser pixels", OpenTypeFixtureTests.SvgMasks);
Run("SVG embedded CSS mask images and their placement match browser pixels", OpenTypeFixtureTests.SvgImageMasks);
Run("SVG CSS linear and repeating-linear mask gradients match browser pixels", OpenTypeFixtureTests.SvgLinearMaskGradients);
Run("SVG CSS radial, conic and repeating mask gradients match browser pixels", OpenTypeFixtureTests.SvgRadialConicMaskGradients);
Run("SVG CSS mask and gradient calculations match browser pixels", OpenTypeFixtureTests.SvgMaskCalculations);
Run("SVG CSS Oklab and polar mask color interpolation match browser pixels", OpenTypeFixtureTests.SvgMaskPolarColors);
Run("SVG CSS mask gradients match browser pixels for Lab, LCH and wide RGB", OpenTypeFixtureTests.SvgMaskWideColors);
Run("SVG mask gradients preserve wide and missing color stop components", OpenTypeFixtureTests.SvgMaskColorStops);
Run("SVG glyph stylesheets match browser pixels for selector, paint and mask cascade", OpenTypeFixtureTests.SvgStyles);
Run("SVG stroked glyphs match browser pixels for caps, joins, gradients and transformed shapes", OpenTypeFixtureTests.SvgStrokes);
Run("SVG dashed glyphs match browser pixels across curved paths and closed seams", OpenTypeFixtureTests.SvgDashes);
Run("Numerical SVG colors and inherited currentColor match browser pixels", OpenTypeFixtureTests.SvgRgb);
Run("SVG CSS color functions, currentColor and gradient stops match browser pixels", OpenTypeFixtureTests.SvgCssColors);
Run("SVG font palette variables, opacity and fallback colors match browser pixels", OpenTypeFixtureTests.SvgPalettes);
Run("SVG custom properties, fallback cycles, paint and CSS masks match browser pixels", OpenTypeFixtureTests.SvgVariables);
Run("Imported SVG and COLR faces honor request and style palettes in retained layouts", OpenTypeFixtureTests.SelectPalette);
Run("SVG embedded PNG and JPEG glyph images match independent browser pixels", OpenTypeFixtureTests.SvgImages);
Run("Original Noto writing-hand SVGs match browser references for every skin tone", OpenTypeFixtureTests.NotoHandwriting);
Run("Presentation selectors choose individual glyphs in mixed color fonts", OpenTypeFixtureTests.MixedPresentation);
Run("Imported collections preserve nonzero variable TrueType and color CFF2 faces", OpenTypeFixtureTests.CollectionFaces);
Run("Overlapping CFF2 contours preserve coverage across variation instances", OpenTypeFixtureTests.Cff2Overlap);
Run("Imported TrueType point attachments match independent flattened outlines", OpenTypeFixtureTests.PointAttachedOutlines);
Run("Transformed TrueType components match independent flattened outlines", OpenTypeFixtureTests.CompositeTransforms);
Run("TrueType phantom-point attachments match independent flattened outlines", OpenTypeFixtureTests.PhantomPointAttachments);
Run("Shared line ranges, truncation, justification and block measurement", TextLayoutTests.SharedLayout);
Run("Retained layout preserves editing stops for invisible graphemes", TextLayoutTests.InvisibleGraphemeStops);
Run("Retained font drawing preserves ink and caret geometry", TextLayoutTests.RetainedDrawing);
Run("Published font geometry stays read-only while legacy arrays remain caller-owned", TextLayoutTests.ReadOnlyRetainedGeometry);
Run("Legacy text wrapping respects the shared layout cache limits and dictionary context", TextLayoutTests.BoundWrappedLayoutCache);
Run("Vertical wrapping updates measurement, ink and editing when the dictionary changes", TextLayoutTests.VerticalDictionaryChanges);
Run("Horizontal and vertical ellipses use the final original source caret", TextLayoutTests.EllipsisUsesVisibleSourceCaret);
Run("Justification preserves the visible edges of invisible grapheme carets", TextLayoutTests.JustificationKeepsInvisibleCaretEdges);
Run("Text tracking gaps hit the nearest retained visual caret", TextLayoutTests.TrackingGapHitsNearestEdge);
Run("Overlapping glyphs preserve visual caret order around invisible controls", TextLayoutTests.OverlappingCaretsFollowVisualEdges);
Run("Overlapping glyphs hit the nearest visual caret edge", TextLayoutTests.OverlappingCellsHitNearestEdge);
Run("Hard break markers stay outside overlapping glyph cells", TextLayoutTests.HardBreakKeepsOverlappingCaretEdges);
Run("Font contexts recover fitting prefixes across wrapping and trimming", TextLayoutTests.ContextualFitting);
Run("Justification preserves contextual shaping across line-break opportunities", TextLayoutTests.JustificationPreservesShapedRuns);
Run("Invisible graphemes inside ligatures share a caret coordinate", TextLayoutTests.InvisibleStopsInsideLigatures);
Run("Line fitting crosses several overflowing prefixes of an imported ligature", TextLayoutTests.LigatureFitting);
Run("Horizontal ellipsis probes visible text and skips distant fallback glyphs", TextLayoutTests.BoundedEllipsis);
Run("Contextual ellipsis shares glyphs, measurement and source editing geometry", TextLayoutTests.ContextualEllipsis);
Run("Natural font metrics, painting, bounds and atlas preparation share positioned runs", TextLayoutTests.NaturalDrawing);
Run("Widget text helpers paint the same pixels as the retained paragraph", FontRenderingContractTests.WidgetDrawing);
Run("Label measurement and drawing share width and height constraints", FontRenderingContractTests.LabelLayoutConstraints);
Run("Padded stacks measure the rows and columns that they draw", FontRenderingContractTests.StackPanelTextConstraints);
Run("Anchored grid and wrap panels measure the text rows they place", FontRenderingContractTests.AnchoredFlowTextConstraints);
Run("Split panes remeasure text at the allocated size", FontRenderingContractTests.SplitPaneTextConstraints);
Run("Status bar rows and actions share the arranged text width", FontRenderingContractTests.InfoBarWrappedContent);
Run("Direct multiline drawing shares centered and right-aligned retained rows", FontRenderingContractTests.AlignedUnwrappedDrawing);
Run("Matrix text drawing honors the current multiplied color and opacity", FontRenderingContractTests.MatrixTextColor);
Run("Text layer ordering is stable across rows, bidi runs and drawing APIs", FontRenderingContractTests.LayerOrderAcrossRuns);
Run("Markdown draws font layers across directional and styled runs", FontRenderingContractTests.MarkdownLayerOrder);
Run("Colored drawing accepts literal carets and keeps their visible measurement", FontRenderingContractTests.ColoredTextLiterals);
Run("Searchable virtual combo preserves original indices and IME selection", UiEditingTests.SearchCombo);
Run("Numeric draft validation, localized steps and bounds", UiEditingTests.NumericInput);
Run("Exclusive radio options and directional navigation", UiEditingTests.RadioGroup);
Run("Headless text editing preserves graphemes, history and secure boundaries", TextEditorStateTests.Editing);
Run("Headless native edits preserve offset mapping, affinity and composition", TextEditorStateTests.NativeInput);
Run("Text input publishes one settled selection per committed edit", TextEditorStateTests.Notifications);
Run("Editor options keep read-only, secure and clipboard state consistent", UiEditingTests.EditorOptions);
Run("Editor options preserve selection, validation, limits and undo boundaries", UiEditingTests.EditorPolicies);
Run("Chat editing separates submission, preedit and layout constraints", UiEditingTests.ChatEditing);
Run("Editor options align pointer hits, clear buttons and selection drops", UiEditingTests.EditorPointerOptions);
Run("Multiline editing, soft wraps, native composition and undo", UiEditingTests.Multiline);
Run("Double-click uses Unicode words and whole graphemes", UiEditingTests.UnicodeWordSelection);
Run("Double-click uses the visible word at overlapping glyph cells", UiEditingTests.DoubleClickOverlappingWords);
Run("Dragging a double-click selection preserves whole words across directions and rows", UiEditingTests.DragFromDoubleClickSelectsWholeWords);
Run("Word shortcuts use shared boundaries and undo one complete edit", UiEditingTests.WordEditingShortcuts);
Run("Rejected native replacements preserve selected text, visual caret and undo", UiEditingTests.RejectedReplacementPreservesSelection);
Run("Native editor drafts preserve concurrent application edits and selection", UiEditingTests.MergeNativeEditorDraft);
Run("Native IME replacements preserve emoji, composition and selection", UiEditingTests.NativeEmojiReplacement);
Run("UWP IME updates replace the original selection once and preserve it on cancellation", UiEditingTests.UwpCompositionReplacesOriginalSelection);
Run("Switch short text opens on touch release and preserves the editor on cancellation", SwitchTextInputTests.ReopenShortText);
Run("Switch keyboard confirmation cannot overwrite another editor or a truncated prefill", SwitchTextInputTests.ProtectCommittedText);
Run("Switch suppresses the applet's closing buttons until release", SwitchTextInputTests.IgnoreAppletClosingButtons);
Run("Character messages commit a supplementary scalar as one edit", UiEditingTests.CharacterMessagesCommitWholeScalars);
Run("Root drawing and updates reflow controls when a shared font changes", UiEditingTests.ReflowWhenSharedFontChanges);
Run("Root dictionary changes reflow labels, links and the native text caret", UiEditingTests.ReflowWhenDictionaryContextChanges);
Run("Native editor geometry follows the drawn host and viewport origin", UiEditingTests.NativeCaretFollowsRootOrigin);
Run("Native editor geometry follows virtual keyboard avoidance", UiEditingTests.NativeCaretFollowsKeyboardAvoidance);
Run("Native editor geometry follows changes in framebuffer scale and origin", UiEditingTests.NativeCaretFollowsScreenScale);
Run("Native editor geometry follows scrolling ancestors", UiEditingTests.NativeCaretFollowsAncestorScroll);
Run("Cut waits for clipboard acceptance and preserves a newer selection", UiEditingTests.CutWaitsForClipboard);
Run("Multiline editor hits the clamped hard-break marker it paints", UiEditingTests.HitClampedBreakMarker);
Run("Editor uses fractional text geometry for highlights, composition and clipping", UiEditingTests.PaintFractionalTextGeometry);
Run("Editor pointer selection preserves bidi anchors, pointer identity and focus", UiEditingTests.PointerSelectionPreservesAnchorAndSource);
Run("Stationary editor drags outside the viewport continue scrolling and selecting", UiEditingTests.HoldDragOutsideEditorContinuesSelection);
Run("Multiline placeholders paint wrapped rows while preserving the empty caret", UiEditingTests.WrapMultilinePlaceholder);
Run("Vertical navigation takes its preferred column from the reflowed layout", UiEditingTests.NavigateAfterReflow);
Run("Vertical limits preserve the exact caret among coincident invisible stops", UiEditingTests.NavigateAtVerticalLimits);
Run("Pointer and keyboard preserve both visual sides of a tracking boundary", UiEditingTests.NavigateTrackingEdges);
Run("Editor viewports reveal tracked carets that extend past the advance", UiEditingTests.KeepTrackedCaretInsideViewport);
Run("Arrows collapse coincident selection ends in visual caret order", UiEditingTests.CollapseSelectionAtCoincidentCarets);
Run("Native selection updates preserve soft-wrap affinity and refresh the preferred column", UiEditingTests.ReconcileNativeSelectionGeometry);
Run("Home and End visit the displayed line edges and preserve the shift anchor", UiEditingTests.NavigateLineEdges);
Run("Masked text navigation follows visual wraps and RTL caret stops", UiEditingTests.NavigateMaskedText);
Run("IME caret and masked preedit share the shaped grapheme edges", UiEditingTests.CompositionGraphemes);
Run("Localized edit menu refreshes and wraps for touch on a narrow screen", UiEditingTests.LocalizedEditMenuFitsViewport);
Run("Text edit menu follows input source on hybrid devices and supports controllers", UiEditingTests.EditMenuFollowsInputOnTheSameDevice);
Run("Text edit paste is tied to the original selection", UiEditingTests.MenuPasteWaitsForClipboard);
Run("Direct touch text selection opens the menu on release", UiEditingTests.TextEditMenuAfterTouchDrag);
Run("Text edit menu works with right click, long press and drag handles", UiEditingTests.TextEditMenu);
Run("Caret navigation preserves the active native preedit and replacement range", UiEditingTests.NavigateDuringComposition);
Run("Clicking the committed caret cancels preedit and restores native geometry", UiEditingTests.CancelCompositionAtCaret);
Run("Pointer hits during preedit map visible text back to committed offsets", UiEditingTests.HitTestCompositionPreview);
RunGraphics2D();
RunInputChecks();
Run("Focused UI narration, privacy and suspend", HostFeatureTests.Narration);
Run("Focused slider narration follows game number formatting", HostFeatureTests.LocalizedSliderNarration);
Run("System accessibility snapshots protect passwords and reject stale controls", HostFeatureTests.AccessibilityTree);
Run("System language follows the host independently of game localization", HostFeatureTests.SystemLanguage);
Run("Device locale selection belongs to project localization, not the editor", HostFeatureTests.ProjectLocaleSelection);
Run("Public storage, buffer and view ownership contracts", PublicContractTests.Run);
Run("Storage partitions and interrupted fixed saves", GameStorageTests.Run);
Run("Registry types, missing values and empty strings", GameStorageTests.RegistryTypes);
Run("Settings preserve damaged data and merge concurrent writers", GameStorageTests.RegistryRecovery);
Run("Settings recover invalid UTF-8 and unpaired Unicode escapes", GameStorageTests.RegistryTextRecovery);
Run("System notifications replace pending deadlines and retain activation payloads", () => NotificationTests.Run().GetAwaiter().GetResult());
Run("System dialogs serialize file requests and preserve exports on failure", () => SystemInteractionTests.RunAsync().GetAwaiter().GetResult());
Run("Texture blocks match fixed RGBA bytes and reject invalid layouts", TextureDecoderTests.Run);
Run("Asset mip metadata and variable Basis formats survive packing and software fallback", AssetTextureTests.Codecs);
Run("RGBA asset readback preserves packed pixel values", AssetReadbackEndianTests.Run);
RunAssetLifetime();
Run("Packed texture bytes stay little-endian across architectures", PackedTextureEndianTests.Run);
Run("Application metadata preserves templates and escapes titles", AppMetadataTests.Run);
Run("App icons generate platform assets and composite optional layers", AppIconTests.Run);
Run("Localized, quality and density resource variants", ResourceVariantTests.Run);
RunRuntimeChecks();
Run("Catalog snapshots never share editable builder data", AssetDeliveryTests.Snapshot);
Run("Recover corrupt cached catalogs without mixing versions", () => AssetDeliveryTests.CatalogRecovery().GetAwaiter().GetResult());
Run("Native offline, on-demand and independent catalog update delivery", () => AssetDeliveryTests.Run().GetAwaiter().GetResult());
Run("Resource profiles, overrides, sizing and persistent cache", ResourceBuildTests.Profiles);
Run("Independent bundles are deterministic, shared, lazy and content addressed", AssetBundleTests.RoundTrip);
Run("Portable content views survive interrupted updates and concurrent reads", AssetStorageTests.Portable);
Run("Native Markdown layout, drawing and delegated link activation", UiMarkdownTests.Reader);
Run("Stretch preserves Markdown rendering and hit testing without explicit anchors", UiMarkdownTests.StretchInScrollView);
Run("Fractional Markdown and scroll view clips paint where links are hittable", UiMarkdownTests.FractionalClipsMatchLinkHits);
Run("A narrowed scroll viewport measures the last Markdown row and link", UiMarkdownTests.ScrollToLastLinkInNarrowViewport);
Run("Markdown pointer and keyboard selection follow the retained visual line", UiMarkdownTests.VisualSelection);
Run("Markdown blends selection once across overlapping text and inline images", UiMarkdownTests.PaintSelectionCoverageOnce);
Run("Markdown clicks and drags prefer the displayed row before its horizontal edge", UiMarkdownTests.HitWrappedRows);
Run("Markdown visual selection reverses across paragraphs of different directions", UiMarkdownTests.ReverseAcrossParagraphs);
Run("Panel borders remain inside a clipped scroll viewport", UiBasicControlTests.PanelBorderInScrollView);
Run("Nested scroll views choose the drag target and preserve scrollbar capture", UiBasicControlTests.NestedScrollDragging);
Run("Control borders and highlights stay within their pixel bounds", UiBasicControlTests.ControlBordersInsideBounds);
Run("Read-only progress range, orientation and native fill", UiBasicControlTests.ProgressBar);
Run("Compact loading ring rotates in the progress palette", UiBasicControlTests.ProgressRing);
Run("Inline status severity, action and dismissal", UiBasicControlTests.InfoBar);
Run("Temporary HUD notices stack and keep input on the page", UiBasicControlTests.Toast);
Run("UI pickup and drop use captured pointers and focus navigation", UiBasicControlTests.DragDrop);
Run("Split panes clamp and resize through pointer and focus navigation", UiBasicControlTests.SplitView);
Run("Tree navigation, stable selection and virtual rows", UiBasicControlTests.TreeView);
Run("Virtual data grid keeps fixed columns and source row identity through sorting", UiBasicControlTests.DataGrid);
Run("Separator measurement, centered stroke and hit testing", UiBasicControlTests.Separator);
Run("Expander layout, delegated state changes and retained children", UiBasicControlTests.Expander);
Run("Anchored combo placement, selection, cancellation and focus", NewUiTests.ComboBox);
Run("Tab headers, shoulder commands and per-page focus", NewUiTests.Tabs);
Run("Responsive equal columns and natural-width wrapping", NewUiTests.FlowLayout);
Run("Virtual rows recycle without losing logical input state", NewUiTests.VirtualList);
Run("Passive tooltips, secondary clicks and cancelable long presses", NewUiTests.PopupActions);
Run("Popups and vertical labels reuse measured text geometry", NewUiTests.RetainedText);
Run("Native Markdown tables, grapheme selection and heading navigation", NewUiTests.MarkdownReading);
RunUiRouting();
Run("Input skips detached, hidden and disabled focus targets", UiFocusTests.InvalidFocus);
Run("Safe-area updates move layout and hit targets and restore the whole window", HostFeatureTests.SafeArea);
Run("Screen scaling shares scene, UI and input geometry", ScreenScaleTests.Run);
Run("Safe-area layout respects ignored edges at half resolution", HostFeatureTests.SafeAreaIgnoredEdgesAtHalfResolution);
Run("Cocos particle package and resource contract", CocosParticleTests.ResourceContract);
Run("Cocos plist imports and binary definitions", CocosParticleTests.Import);
Run("Cocos emission, gravity, radius and lifecycle", CocosParticleTests.Simulation);
Run("Cocos FREE, RELATIVE and GROUPED transforms", CocosParticleTests.Transforms);
Run("Cocos resource leases and WindEngine particle rendering", CocosParticleTests.ResourcesAndRendering);
Run("Bundle packages, scopes and lifetime", ResourceLifetime);
Run("Custom resource packages preload and release groups", ResourcePackageTests.Run);
Run("Bundled static meshes share geometry and lease engine textures", StaticModelTests.BundledInstances);
Run("Lit skinned pose, fog and transparent draw order", SkinnedModelTests.LitTransparentPose);
Run("Skeletal clips sample, blend and update independent dynamic meshes", SkinnedModelTests.SampleAndDraw);
Run("GPU skinning shares geometry, preserves instance palettes, and falls back per primitive", SkinnedModelTests.SharedGpuGeometry);
Run("glTF skins remap hierarchy, inverse binds, normalized weights and step tracks", SkinnedGltfTests.CompileAndSample);
Run("Perspective projection, inverse depth and world-space picking rays", Camera3DTests.ProjectionAndRays);
RunVideoChecks();
void RunVideoChecks()
{
    Run("Bundled H.264 and AAC playback on the engine thread", VideoTests.BundlePlayback);
    Run("Video clock follows output across transport changes, looping and underrun", VideoOutputTests.Transport);
    Run("Concurrent video streams leave queued music and each other intact", VideoOutputTests.Concurrent);
    Run("Scheduled PCM follows the device clock and cancels unconsumed samples", VideoOutputTests.ScheduledPlayback);
    Run("Video ownership, custom backends and failed callbacks", VideoOutputTests.Ownership);
}
Run("Resident text decoding preserves stream and Unicode semantics", ResidentText);
Run("Bundle writer is deterministic", Determinism);
Run("Localization switches tables transactionally", LocalizationSwitch);
Run("Locale fallback follows ordered preferences and project rules", LocaleLookup);
Run("Locale fallback loads registered tables in order and falls back per key", LocalizationLookupTables);
Run("Editor menu translations support project overrides, per-locale fallback and varied scripts", EditorMenuLocalization);
Run("Dependency leases and cycles", Dependencies);
Run("DrawingContext ownership and matrix translation", Rendering);
Run("Whole-frame resolution preserves draw, touch, safe-area and IME coordinates", FrameResolutionTests.Run);
Run("Queued pointers retain the viewport at sample time", FrameResolutionTests.QueuedPointers);
Run("Device multiply and screen use premultiplied alpha", DeviceBlendModes);
Run("Generated API stores references", GeneratedApi);
Run("Embedded fonts and application lifetime", ApplicationLifetime);
RunAudioChecks();
void RunAudioChecks()
{
    RunInteractiveChecks();
    Run("One device submission per audio update", AudioSubmission);
    Run("Shared sound slots, stale handles and normalized gain", AudioTests.Effects);
    Run("Layered seek, pause ownership, gain and fade boundaries", AudioTests.Transport);
    Run("Compressed streams preserve PCM across irregular block sizes", AudioTests.Streams);
    Run("Ogg end seeks preserve the final PCM and release the music lock", OggSeekTests.Run);
    Run("Queued mixing, underruns and concurrent discard", AudioTests.Buffers);
    Run("AAudio to OpenSL producer handoff", AudioTests.AndroidOutput);
}
Run("Audio resource leases release active voices", AudioLifetime);
Run("RIFF float PCM keeps the same samples on either byte order", WavEndianTests.FloatPcm);
Run("MS ADPCM trims block padding before resampling", MsAdpcmFactFrames);
Run("MS ADPCM without a usable fact length keeps the decoded frames", MsAdpcmLegacyFrames);
Run("Spatial mono mixing and voice pause", SpatialMediaTests.Audio);
Run("Microphone permission and capture lifetime", () => SpatialMediaTests.Capture().GetAwaiter().GetResult());
Run("Vertex streams, topologies and dynamic replacement", VertexGeometryTests.Run);
Run("Bounded spatial intersections", SpatialMediaTests.Bounds);
Run("Music resources own decoder and playback lifetime", MusicLifetime);
Run("Spine binary floats preserve big-endian values", SpineBinaryEndianTests.Run);
Run("WindFX source hashes preserve their little-endian encoding", WindFxSourceHashTests.Run);
RunShaderChecks();
Run("Ogg page fields decode consistently on either byte order", OggEndianTests.Run);
Run("Bundled MP3 decodes, seeks and loops through the default music registry", Mp3MusicTests.BundlePlayback);
Run("Decoded tracker modules keep independent playback cursors and PCM", TrackerMusicTests.SharedPlayback);
Run("Bundled tracker layers share samples and release independently", TrackerMusicTests.BundlePlayback);
Run("Noto collection switches regional faces", FontCultures);
Run("Business font resources own styles, fallback and leases", EngineCompletionTests.Fonts);
Run("Application failures complete cleanup", EngineCompletionTests.Cleanup);
Run("Simulation and presentation policies are independent", EngineCompletionTests.Timing);
Run("GPU texture bundles, compiled atlas and channel order", PipelineTests.Images);
Run("Web fullscreen follows the confirmed browser state", BrowserTextureTests.FullScreenState);
Run("Graphics capability profiles and upload fallbacks", BrowserTextureTests.Capabilities);
Run("Dynamic GPU memory estimates, overrides and fallback", BrowserTextureTests.DynamicBudgets);
Run("Texture budget, restoration and eviction safety", BrowserTextureTests.MemoryBudget);
Run("WebGL and WebGPU image leases preserve group textures", BrowserTextureTests.GroupLifetime);
Run("Compressed bundles preserve large binary and texture assets", PipelineTests.Compression);
Run("Spine compiler and runtime share the resource contract", PipelineTests.SpineContract);
Run("Spine resource IDs load real skeletons", PipelineTests.Spine);
Run("Unload failures release dependency payloads", UnloadFailures);
RunApplicationChecks();

void RunAssetLifetime()
{
    Run("Views resolve nested dependencies, rollback and retain old leases", PlayerPackTests.Views);
    Run("Player archives enforce policy, mod permissions, ordering and dependencies", PlayerPackTests.Archives);
    Run("Game profiles expose only authored overrides", PlayerPackTests.Profiles);
    Run("Offline content rebuilds discard history and roll back failed writes", AssetStorageTests.OfflineArchive);
    Run("Offline cleanup respects shared and optional bundles across catalogs", AssetStorageTests.OfflineBundles);
    Run("Nested immutable pages preserve siblings, padding and detached storage", AssetReadbackEndianTests.Ownership);
    Run("Reading a tiny device region allocates no page-sized scratch storage", AssetReadbackEndianTests.SmallRegion);
    Run("WebGPU immutable reads and transactional single-upload replacement", BrowserTextureTests.ImmutablePage);
    Run("WebGL and WebGPU preserve textures and cached glyphs across resize", BrowserTextureTests.ResizePreservesTextures);
    Run("Shared preparation faults, retry, shutdown and cancellation", ResourcePreparationTests.Run);
    Run("Resource diagnostics modes, allocation-free snapshots and abandoned leases", ResourcePackageTests.Diagnostics);
    Run("Preload budgets, shared view pins and immutable statistics", ResourcePreparationTests.Budget);
    Run("Shared preload frame, asynchronous priority, cancellation and multiple pumps", ResourcePreparationTests.PriorityAndFrames);
    Run("Preload priority controls background reservations", ResourcePreparationTests.PriorityWorkers);
    Run("Prioritized preload failure reaches only the owning group", ResourcePreparationTests.PriorityFailure);
    Run("Idle decoder buffers expire without revoking borrowed bytes", ResourcePreparationTests.IdleBuffers);
    Run("Transient payloads and streams retire once even when release fails", ResourcePreparationTests.Lifetime);
    Run("Bundled fonts share one decoded buffer and retire it with the last lease", FontPipelineTests.PackedFontsShareResidentStorage);
}

void RunInputChecks()
{
    Run("Queued hold, scaled projection and original timestamps", InputReplayTests.Projection);
    Run("Text composition, UTF-16 selection, focus and synchronous flush", InputReplayTests.TextSession);
    Run("Input routing, keyboard edges and polled snapshots", InputReplayTests.Order);
    Run("UI navigation mapping preserves gameplay and keyboard frames", InputReplayTests.NavigationMapping);
    Run("Stable seats, explicit controller selection, motor ownership and failures", InputReplayTests.Controllers);
    Run("Reset, focus, callback disposal and thread ownership", InputReplayTests.Lifetime);
    Run("Key names, virtual pad, button mapping and timed output", InputReplayTests.BindingsAndTimer);
    Run("Four physical gamepad seats and frame allocations", HostFeatureTests.Gamepads);
    Run("Middle-button drag outside, chorded release and two-axis wheel after focus reset", HostFeatureTests.MouseDraggingAndWheel);
    Run("Player capabilities, independent dead zones and simultaneous motors", EngineCompletionTests.PlayerGamepads);
    Run("Shared tap, double tap, hold, flick and two-contact pinch", EngineCompletionTests.TouchGestures);
    Run("Touch gestures survive mouse cancellation between Android contact edges", EngineCompletionTests.TouchAfterMouseCancel);
}

void RunApplicationChecks()
{
    Run("Application lifecycle and frame order", ApplicationTests.Order);
    Run("Application rejects invalid transitions and defers disposal", ApplicationTests.InvalidTransitions);
    Run("Application drops failed frames and releases services", ApplicationTests.Failures);
    Run("Host factory reclaims partially constructed services", ApplicationTests.Construction);
    Run("Pacing clocks, variable steps and simulated host", ApplicationTests.Clocks);
    Run("Presentation policies, display cadence and independent updates", ApplicationTests.Presentation);
    Run("Resource continuations stay on their own application", ApplicationTests.Isolation);
    Run("AppLoop restores application context across async and native callbacks", AppLoopTests.Continuations);
    Run("AppLoop bounds work and coalesces wake signals", AppLoopTests.Pumping);
    Run("AppLoop dispatch, cancellation and shutdown", AppLoopTests.DispatchAndShutdown);
    Run("AppLoop shutdown and cancellation races", AppLoopTests.Races);
    Run("Notification shutdown releases native waits", NotificationTests.Shutdown);
}
Console.WriteLine($"PASS: {passed} scenarios on {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
void RunGraphics2D()
{
    Run("Ordered clipped command geometry, state, UVs and matrices", GraphicsDrawingTests.Commands);
    Run("Shape, path and inverse masks, nesting and scope lifetime", MaskTests.Geometry);
    Run("Alpha masks, atlas snapshots, texture UVs and batch boundaries", MaskTests.Alpha);
    Run("UI masks align child drawing with scaled hit tests", MaskTests.Ui);
    Run("Axis-aligned sprites match clipped quads and validate hidden textures", GraphicsDrawingTests.SpriteClipping);
    Run("Rectangle outlines cover each border pixel once within the fill bounds", GraphicsDrawingTests.RectangleOutlines);
    Run("CPU buffers, device locks, nested atlas uploads and invalidation", ImageTransferTests.Run);
    Run("Locked upload rescaling rolls back and retries on the same texture", ImageTransferTests.ScaleAndRetry);
    Run("Image frame sequences recompute independently of explicit maps and delays", ImageTransferTests.Animation);
    Run("Scoped CPU writes, texture renewal and device ownership", ImageTransferTests.Lifetime);
    Run("Render attachment identity, conflicts and failed binding rollback", ImageTransferTests.Targets);
    Run("Concave arrows, self-intersections and circular fans", GraphicsDrawingTests.PolygonParity);
    Run("DrawingContext image, primitive and polygon pixels", GraphicsDrawingTests.Pixels);
    Run("Polygon scratch space and tall clipped spans", GraphicsDrawingTests.PolygonWorkspace);
    Run("DrawingContext nested snapshots and color multipliers", GraphicsDrawingTests.Snapshots);
    Run("Concave polygon tessellation", PolygonAllocation);
    Run("DrawingContext state and triangle allocations", GraphicsDrawingTests.Allocations);
    Run("DrawingContext reset and pool isolation", GraphicsDrawingTests.Reuse);
    Run("DrawingContext acquisition and font exception cleanup", GraphicsDrawingTests.Exceptions);
    Run("Nested graphics scopes restore targets and reject stale returns", GraphicsDrawingTests.Scopes);
    Run("UI drawing failures return nested graphics", GraphicsDrawingTests.UiException);
    Run("Colored text metrics and failure state", GraphicsDrawingTests.Text);
}

void RunUiRouting()
{
    Run("Nested scroll views pass wheel events to the next movable ancestor", UiBasicControlTests.NestedScrollWheel);
    Run("Nested wheel inertia and edge bounce stay with one scroll view", UiBasicControlTests.NestedWheelInertia);
    Run("Scoped commands and activation respect control overrides, modal changes and callback removal", UiRoutingTests.ScopedActions);
    Run("Gamepad callbacks, navigation memory, hints and independent right stick targets", UiRoutingTests.GamepadBindings);
    Run("Focus snapshots and touch queries separate blocked, routed and captured input", UiRoutingTests.InputQueries);
    Run("Touch identity survives aliasing, crossing, root changes and cancellation", UiRoutingTests.TouchIdentity);
    Run("Modal boundaries contain keyboard and gamepad commands and allow dismissal", UiRoutingTests.ModalCommands);
    Run("Screen and root registrations survive callbacks, closure and reuse", UiRoutingTests.RegistrationLifetime);
    Run("Direct ScreenRoot controls receive native composition and committed text", UiEditingTests.DirectScreenInput);
    Run("Only the active root owns native composition and caret geometry", UiEditingTests.CrossRootTextInput);
    Run("Background taps leave a dismissed software keyboard closed", UiEditingTests.BackgroundTapAfterKeyboardDismissal);
    Run("A focused editor can request its software keyboard without restarting text input", UiEditingTests.FocusedEditorRequestsSoftwareKeyboard);
    Run("Oversized editors keep the active line above the keyboard", UiEditingTests.TallEditorAvoidsKeyboard);
    Run("Keyboard avoidance scrolls forms, moves dialogs and docks input bars locally", UiEditingTests.LocalKeyboardAvoidance);
    Run("Detaching a root clears both pointer capture levels", UiRoutingTests.Detach);
    Run("Pointer callbacks may close roots or cancel input without duplicate release", UiRoutingTests.ReentrantDispatch);
    Run("Keyboard traversal stays in the top modal until it closes", UiRoutingTests.ModalNavigation);
    Run("Tab traversal preserves order and wraps across equal and extreme indices", UiRoutingTests.TabOrder);
    Run("Text key repeat ends on cancellation and root changes", UiRoutingTests.CancelRepeat);
    Run("Keyboard, gamepad and accessibility agree on page and modal focus", UiRoutingTests.ScreenNavigation);
    Run("Focus callbacks can redirect a pending focus change", UiRoutingTests.FocusRedirect);
}

void Run(string name, Action test)
{
    test();
    passed++;
    Console.WriteLine("PASS " + name);
}

static void Assert(bool value, string message = "Assertion failed")
{
    if (!value)
    {
        throw new Exception(message);
    }
}

static void Throws<T>(Action action)
    where T : Exception
{
    try
    {
        action();
    }
    catch (T)
    {
        return;
    }

    throw new Exception("Expected " + typeof(T).Name);
}

static CompiledResource Data(string id, string text, string type = "wind.binary", string group = "shared") => new(id, group, type, 1, Encoding.UTF8.GetBytes(text));
static void Mount(ResourceManager manager, string package, params CompiledResource[] resources) =>
    manager.Mount(new TestCatalog(package, resources).Open());

static ResourceManager Manager()
{
    ResourceManager result = new();
    result.Register(new BinaryResourceLoader());
    result.Register(new LocalizationLoader());
    return result;
}

static void ResourceLifetime()
{
    using ResourceManager manager = Manager();
    Mount(manager, "engine", Data("SHARED", "engine"), Data("FALLBACK", "fallback"), Data("WRONG", "valid"));
    Mount(manager, "game", Data("SHARED", "game"), Data("WRONG", "[K]\ntext", "wind.localization"));
    ResourceScope scope = new("game", "engine");
    ResourceRef<BinaryResource> reference = manager.Get<BinaryResource>("SHARED", scope);
    Assert(reference.Id == new ResourceId("game", "SHARED"));
    Throws<InvalidOperationException>(() => _ = reference.Value);
    Throws<InvalidCastException>(() => manager.Get<BinaryResource>("WRONG", scope));
    Throws<KeyNotFoundException>(() => manager.Get<BinaryResource>("game:FALLBACK", scope));
    Assert(manager.Get<BinaryResource>("FALLBACK", scope).Id.Package == "engine");
    BinaryResource old;
    ReadOnlyMemoryStream slice;
    using (var canceled = reference.BeginGroupPreload())
    {
        Throws<InvalidOperationException>(() => manager.Unmount("game"));
        _ = canceled.Advance(TimeSpan.Zero);
    }
    using (var preload = reference.BeginGroupPreload())
    {
        using var shared = reference.BeginGroupPreload();
        int passes = 0;
        while (!preload.Advance(TimeSpan.Zero)) Assert(++passes < 256);
        Assert(shared.Advance(TimeSpan.FromSeconds(1)));
        using var loaded = reference.Load();
        Assert(Encoding.UTF8.GetString(loaded.Value.Bytes.Span) == "game");
    }
    using (ResourceLease<BinaryResource> lease = reference.Load())
    {
        old = lease.Value;
        slice = new ReadOnlyMemoryStream(old.Bytes);
        Assert(Encoding.UTF8.GetString(old.Bytes.Span) == "game");
        using ResourceLease<BinaryResource> engine = manager.Get<BinaryResource>(new ResourceId("engine", "SHARED")).Load();
        Assert(Encoding.UTF8.GetString(engine.Value.Bytes.Span) == "engine");
        Throws<InvalidOperationException>(() => manager.Unmount("game"));
    }

    Throws<InvalidOperationException>(() => _ = reference.Value);
    Assert(slice.ReadUtf8TextToEnd() == "game");
    slice.Dispose();
    using (ResourceLease<BinaryResource> lease = reference.Load())
    {
        Assert(!ReferenceEquals(old, lease.Value));
    }

    manager.Unmount("game");
    Throws<InvalidOperationException>(() => reference.Load());
    Throws<InvalidOperationException>(() => _ = reference.Value);
}

static void ResidentText()
{
    const string text = "角色 / 骨骼 🎮";
    foreach (Encoding encoding in new[] { Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode,
        Encoding.UTF32, new UTF32Encoding(true, true) })
        Compare([.. encoding.GetPreamble(), .. encoding.GetBytes(text)]);
    Compare(Encoding.UTF8.GetBytes(text));
    Compare([0x41, 0xE4, 0xB8]);
    Compare([0xEF, 0xBB]);
    Compare([]);

    static void Compare(byte[] bytes)
    {
        using var original = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, true);
        byte[] prefixed = [1, 2, .. bytes];
        using var resident = new ReadOnlyMemoryStream(prefixed) { Position = 2 };
        Assert(resident.ReadUtf8TextToEnd() == original.ReadToEnd() && resident.Position == prefixed.Length);
        resident.Position++;
        Assert(resident.ReadUtf8TextToEnd() == "" && resident.Position == prefixed.Length + 1);
    }
}

static void Determinism()
{
    CompiledResource[] entries = Enumerable.Range(0, 70).Select(i => Data("ID_" + i, "value" + i, group: "GROUP_" + i)).ToArray();
    var first = new TestCatalog("sample", entries);
    var second = new TestCatalog("sample", entries.Reverse());
    using var left = first.OpenRead("sample.catalog");
    using var right = second.OpenRead("sample.catalog");
    Assert(System.Security.Cryptography.SHA256.HashData(left).SequenceEqual(System.Security.Cryptography.SHA256.HashData(right)));
    using ResourceManager manager = Manager();
    var package = first.Open();
    manager.Mount(package);
    var declared = package.Descriptors[0];
    var foreign = new ResourceDescriptor(declared.Id, declared.Type, declared.FormatVersion, declared.Group, "undeclared");
    Throws<ArgumentException>(() => package.Acquire(foreign));
    foreach (CompiledResource entry in entries)
    {
        using ResourceLease<BinaryResource> lease = manager.Get<BinaryResource>(new ResourceId("sample", entry.Id)).Load();
        Assert(lease.Value.Bytes.Span.SequenceEqual(entry.Data.Span));
    }

    Throws<InvalidDataException>(() => new WindEngine.Assets.AssetPackage("wrong", "sample.catalog", first));
    Throws<InvalidDataException>(() => new TestCatalog("sample", [Data("SAME", "a"), Data("SAME", "b")]));
    manager.Unmount("sample");
    Throws<ObjectDisposedException>(() => package.Acquire(declared));
}

static void LocalizationSwitch()
{
    using ResourceManager manager = Manager();
    Mount(manager, "game", Data("LOC_ZH", "[START]\n开始\n[LINES]\n一\n二", "wind.localization"), Data("LOC_EN", "[START]\nStart", "wind.localization"), Data("BAD", "[K]\na\n[K]\nb", "wind.localization"));
    using Localization localization = new(manager);
    int changed = 0;
    localization.Changed += () => changed++;
    localization.SetCulture("zh-CN", new ResourceId("game", "LOC_ZH"));
    Assert(localization.Translate("[START]") == "开始");
    Assert(localization.Translate("LINES").Replace("\r\n", "\n") == "一\n二");
    Throws<InvalidDataException>(() => localization.SetCulture("bad", new ResourceId("game", "BAD")));
    Assert(localization.Culture == "zh-CN" && changed == 1);
    localization.SetCulture("en", new ResourceId("game", "LOC_EN"));
    Assert(localization.Translate("START") == "Start" && changed == 2);
}

static void LocaleLookup()
{
    var lookup = LocalizationFallback.Default;
    Assert(lookup.GetCandidates([" PT_BR_u_nu_latn ", "pt", "fr-CA"]).SequenceEqual(
        ["pt-br", "pt", "fr-ca", "fr"]));
    Assert(lookup.GetCandidates(["zh-HK", "zh-CN"]).SequenceEqual(
        ["zh-hk", "zh-hant-hk", "zh-hant", "zh-cn", "zh-hans-cn", "zh-hans", "zh"]));
    Assert(lookup.FindBestMatch(["zh-HK"], ["zh", "zh-Hans"]) == null);
    Assert(lookup.FindBestMatch(["zh-HK"], ["zh-Hant-HK", "zh-Hant"]) == "zh-Hant-HK");
    Assert(lookup.FindBestMatch(["pt-BR"], ["pt-PT", "en"]) == null, "Never guess a sibling region by default.");
    Assert(lookup.FindBestMatch(["de-CH", "fr_CA"], ["EN", "fr", "fr-CA"]) == "fr-CA");
    Assert(lookup.GetCandidates(["*", "en--US", "de-u", null, "x-fantasy"]).SequenceEqual(["x-fantasy"]));

    var project = new LocalizationFallback(["en-GB", "ja"],
        parentOverrides: new Dictionary<string, string> { ["es-MX"] = "es-419", ["es-419"] = null },
        remaps: new Dictionary<string, string> { ["iw"] = "he" });
    Assert(project.GetCandidates(["es-MX", "iw", "es-419"]).SequenceEqual(
        ["es-mx", "es-419", "he", "en-gb", "en", "ja"]));
    Assert(project.FindBestMatch(["es-MX"], ["es-MX", "es-419"]) == "es-MX");
    Assert(project.FindBestMatch(["iw"], ["iw", "he"]) == "he", "Explicit remap runs before exact lookup.");
    Assert(project.FindBestMatch(["no-NO"], ["en", "ja"]) == "en");

    var exactOnly = new LocalizationFallback(useChineseScriptParents: false, useTagParents: false);
    Assert(exactOnly.GetCandidates(["zh-HK", "sr-Latn-RS"]).SequenceEqual(["zh-hk", "sr-latn-rs"]));
    Throws<ArgumentException>(() => new LocalizationFallback(
        parentOverrides: new Dictionary<string, string> { ["en"] = "en-GB" }));
    Throws<ArgumentException>(() => new LocalizationFallback(
        remaps: new Dictionary<string, string> { ["zh-Hant"] = "zh-HK" }));
    Throws<ArgumentException>(() => new LocalizationFallback(["malformed--tag"]));
}

static void LocalizationLookupTables()
{
    using ResourceManager manager = Manager();
    Mount(manager, "game",
        Data("PT_BR", "[PLAY]\nJogar no Brasil", "wind.localization"),
        Data("PT_PATCH", "[PLAY]\nJogar (novo)", "wind.localization"),
        Data("PT", "[PLAY]\nJogar\n[QUIT]\nSair", "wind.localization"),
        Data("EN", "[PLAY]\nPlay\n[HELP]\nHelp", "wind.localization"),
        Data("BAD", "[DUP]\na\n[DUP]\nb", "wind.localization"));
    using Localization loc = new(manager);
    var available = new Dictionary<string, ResourceId[]>
    {
        ["pt-BR"] = [new("game", "PT_PATCH"), new("game", "PT_BR")],
        ["pt"] = [new("game", "PT")],
        ["en"] = [new("game", "EN")],
        ["fr"] = [],
        ["de"] = [new("game", "BAD")],
    };
    int changed = 0;
    loc.Changed += () => changed++;
    Assert(loc.SetPreferredCulture(["fr-FR", "PT_br"], available, new LocalizationFallback(["en"])));
    Assert(loc.Culture == "pt-BR" && changed == 1);
    Assert(loc.Translate("PLAY") == "Jogar (novo)" && loc.Translate("QUIT") == "Sair" && loc.Translate("HELP") == "Help");
    Assert(loc.Translate("UNKNOWN") == "UNKNOWN");
    Assert(!loc.SetPreferredCulture(["ko"], available) && changed == 1 && loc.Culture == "pt-BR");
    Throws<InvalidDataException>(() => loc.SetPreferredCulture(["pt-BR", "de"], available));
    Assert(loc.Culture == "pt-BR" && changed == 1 && loc.Translate("QUIT") == "Sair");
    Throws<ArgumentException>(() => loc.SetPreferredCulture(["pt-BR"], new Dictionary<string, ResourceId[]>
    {
        ["pt-BR"] = available["pt-BR"],
        ["PT_br"] = available["pt-BR"],
    }));
}

static void EditorMenuLocalization()
{
    using var manager = new ResourceManager(path =>
        TestApp.OpenAssets?.Invoke(path) ?? File.OpenRead(Path.Combine(AppContext.BaseDirectory, path)));
    manager.Register(new LocalizationLoader());
    var engine = manager.MountAssetCatalog("engine", "engine.catalog");
    Assert(engine.Catalog.Startup.Contains("editor_ui"), "The small menu bundle is available for synchronous Web UI reads.");
    Assert(engine.GetBlobBundleFile("EngineStrings.en") != engine.GetBlobBundleFile("NotoSansCjk"),
        "Editing translations cannot invalidate the font bundle.");
    Mount(manager, "game",
        Data("ZH_HK", "[GAME_TITLE]\n遊戲", "wind.localization"),
        Data("ZH_TRAD", "[ui.edit.paste]\n貼到這裡", "wind.localization"),
        Data("EN", "[ui.edit.copy]\nCopy player text", "wind.localization"),
        Data("EO", "[GAME_TITLE]\nLudo\n[ui.edit.cut]\n ", "wind.localization"),
        Data("ES", "[GAME_TITLE]\nJuego", "wind.localization"));
    using var loc = new Localization(manager);
    var catalog = new Dictionary<string, ResourceId[]>
    {
        ["zh-HK"] = [new("game", "ZH_HK")],
        ["zh-Hant"] = [new("game", "ZH_TRAD")],
        ["en"] = [new("game", "EN")],
        ["eo"] = [new("game", "EO")],
        ["es"] = [new("game", "ES")],
    };
    var languageAssets = engine.Catalog.Resources
        .Where(asset => asset.Id.StartsWith(EditorMenuTranslations.ResourcePrefix, StringComparison.Ordinal)).ToArray();
    Assert(languageAssets.Length >= 50, "Each lookup locale is a separate wind.localization resource.");
    foreach (var asset in languageAssets)
    {
        Assert(asset.Type == "wind.localization", "Editor strings use the regular localization loader.");
        using var table = manager.Get<LocalizationTable>(new("engine", asset.Id)).Load();
        Assert(table.Value.Strings.Count == EditorMenuTranslations.Keys.Length);
        foreach (string key in EditorMenuTranslations.Keys)
            Assert(table.Value.Strings.TryGetValue(key, out string text) && !string.IsNullOrWhiteSpace(text));
    }

    loc.SetCulture("zh-HK");
    Assert(Label(0) == "全選", "The selected language uses its script-aware parent.");
    loc.SetCulture("ar-EG");
    Assert(Label(2) == "نسخ");
    loc.SetCulture("unknown");
    Assert(Label(3) == "Paste");
    Assert(loc.SetPreferredCulture(["zh-HK"], catalog, new LocalizationFallback(["en"])));
    Assert(Label(2) == "複製", "Built-in current-language text precedes a later project fallback.");
    Assert(Label(3) == "貼到這裡", "An app can override an individual term in the same locale.");
    Assert(loc.SetPreferredCulture(["eo"], catalog, new LocalizationFallback(["es", "en"])));
    Assert(Label(1) == "Cortar" && Label(3) == "Pegar", "Missing and blank terms follow configured fallback.");
    Assert(loc.SetPreferredCulture(["eo"], catalog, new LocalizationFallback(["en"])));
    Assert(Label(2) == "Copy player text");
    Assert(loc.SetPreferredCulture(["ja-JP", "es"], catalog));
    Assert(Label(2) == "Copiar", "Do not display an earlier OS preference unsupported by the game.");
    loc.SetCulture("ja");
    Assert(Label(0) == "すべて選択", "A manually selected culture takes precedence over the host.");
    loc.SetCulture("ja", new ResourceId("game", "EN"));
    Assert(Label(2) == "Copy player text", "An explicitly supplied untagged table keeps its manual priority.");

    using var legacyManager = Manager();
    using var legacyLocalization = new Localization(legacyManager);
    Assert(legacyLocalization.ResolveEditorMenuText(2, ["ja"]) == "Copy", "Old catalogs without the resource retain safe labels.");

    string Label(int i) => loc.ResolveEditorMenuText(i, loc.EngineTextCandidates);
}

static void Dependencies()
{
    using ResourceManager manager = Manager();
    manager.Register(new DependentLoader());
    Mount(manager, "base", Data("DATA", "shared"));
    Mount(manager, "module", Data("ASSET", "base:DATA", "test.dependent"));
    using (ResourceLease<Dependent> lease = manager.Get<Dependent>(new ResourceId("module", "ASSET")).Load())
    {
        Assert(Encoding.UTF8.GetString(lease.Value.Data.Bytes.Span) == "shared");
        Throws<InvalidOperationException>(() => manager.Unmount("base"));
    }

    manager.Unmount("base");
    manager.Register(new CyclicLoader());
    Mount(manager, "cycle", Data("A", "cycle:B", "test.cycle"), Data("B", "cycle:A", "test.cycle"));
    Throws<InvalidDataException>(() => manager.Get<Cyclic>(new ResourceId("cycle", "A")).Load());
    manager.Unmount("cycle");
}

static void Rendering()
{
    IGraphicsDriver driver = TestGraphics.Create(new TestHost());
    using RenderContext first = new(driver);
    using RenderContext second = new(TestGraphics.Create(new TestHost()));
    using var firstSurface = first.BorrowGraphics();
    using var secondSurface = second.BorrowGraphics();
    DrawingContext a = firstSurface.Graphics;
    a.PushTransform(Transform2D.Identity);
    Assert(first.TransformStack.Count == 1 && second.TransformStack.Count == 0);
    a.PopTransform();
    driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
    a.Clear(Color.Black);
    a.Translate(10, 10);
    Transform2D matrix = Transform2D.Identity;
    matrix.M00 = 4;
    matrix.M11 = 4;
    matrix.M02 = 4;
    matrix.M12 = 4;
    a.BltMatrix(first.WhiteImage, ref matrix, new FRect(0, 0, 32, 32), Color.White, DrawMode.Normal, new Rect(0, 0, 1, 1));
    driver.EndFrame();
    Assert(driver.ReadFrame()[4 * 32 + 4] == unchecked((int)0xFFFFFFFF), "Matrix origin must not inherit DrawingContext translation.");
    Assert(driver.ReadFrame()[14 * 32 + 14] == unchecked((int)0xFF000000));
}

static void GeneratedApi()
{
    string code = ResourceCodeGenerator.Generate("game", "Example", "GameResources", [("IMAGE_ICON", "global::WindEngine.Graphics.Imaging.Image")]);
    Assert(code.Contains("ResourceRef<global::WindEngine.Graphics.Imaging.Image>") && !code.Contains("static") && !code.Contains(".Load("));
    Throws<ArgumentException>(() => ResourceCodeGenerator.Generate("game", "bad;code", "Resources", []));
}

static void DeviceBlendModes()
{
    IGraphicsDriver driver = TestGraphics.Create(new TestHost());
    using RenderContext context = new(driver);
    using var surface = context.BorrowGraphics();
    DrawingContext graphics = surface.Graphics;
    foreach (DrawMode mode in new[]
    {
        DrawMode.Multiply,
        DrawMode.Screen
    }

    )
    {
        foreach (int alpha in new[]
        {
            128,
            255
        }

        )
        {
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            graphics.Clear(new Color(128, 128, 128));
            Transform2D transform = Transform2D.Identity;
            transform.M00 = 4;
            transform.M11 = 4;
            transform.M02 = 4;
            transform.M12 = 4;
            graphics.BltMatrix(context.WhiteImage, ref transform, new FRect(0, 0, 32, 32), new Color(128, 96, 240, alpha), mode, new Rect(0, 0, 1, 1));
            driver.EndFrame();
            uint pixel = (uint)driver.ReadFrame()[4 * 32 + 4];
            Assert((pixel >> 24) == 255, "Opaque destination must stay opaque.");
            int[] channels = [128, 96, 240];
            for (int index = 0; index < channels.Length; index++)
            {
                double source = channels[index] / 255d * alpha / 255d;
                double destination = 128 / 255d;
                double expected = mode == DrawMode.Multiply ? source * destination + destination * (1 - alpha / 255d) : source + destination * (1 - source);
                int actual = (int)((pixel >> (16 - 8 * index)) & 255);
                Assert(Math.Abs(actual - expected * 255) <= 2, $"{mode}, alpha {alpha}: channel {index} = {actual}");
            }
        }
    }
}

static void ApplicationLifetime()
{
    IGraphicsDriver driver = TestGraphics.Create(new TestHost());
    using TestApp app = new(driver);
    app.Initialize();
    app.Tick(TimeSpan.FromSeconds(1d / 60));
    Assert(app.Drawn && app.ObservedCurrent);
    Assert(driver.ReadFrame().ContainsAnyExcept(unchecked((int)0xff000000)), "The embedded font must paint ink.");
    Assert(Application.Current == null);
    app.SetActive(false);
    app.Drawn = false;
    app.Tick(TimeSpan.FromSeconds(1));
    Assert(!app.Drawn);
    app.SetActive(true);
    app.Tick(TimeSpan.FromSeconds(1d / 60));
    Assert(app.Drawn);
}

static void AudioSubmission()
{
    TestAudioDevice device = new();
    using var audio = new AudioService(device);
    for (int i = 0; i < 100; i++) audio.Update();
    Assert(device.Pumps == 100, $"100 updates caused {device.Pumps} pumps.");
    audio.CommitChanges();
    audio.Dispose();
    audio.Dispose();
    Throws<ObjectDisposedException>(audio.Update);
    Assert(device.Pumps == 101);
    using var app = new TestApp(new HeadlessGraphicsDriver(new TestHost()), device);
    app.Initialize();
    foreach (int ms in new[] { 0, 1, 16, 33, 100, 255 })
        app.Tick(TimeSpan.FromMilliseconds(ms));
    app.SetActive(false);
    app.Tick(TimeSpan.FromSeconds(1));
    Assert(device.Pumps == 107, "A tick submits once regardless of simulation step count.");
}

static void AudioLifetime()
{
    using ResourceManager manager = Manager();
    TestAudioDevice device = new();
    using AudioService audio = new(device);
    manager.Register(new SoundResourceLoader(audio));
    using MemoryStream wav = new();
    using (BinaryWriter writer = new(wav, Encoding.UTF8, true))
    {
        writer.Write("RIFF"u8);
        writer.Write(56);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)2);
        writer.Write(44100);
        writer.Write(176400);
        writer.Write((short)4);
        writer.Write((short)16);
        writer.Write("fact"u8);
        writer.Write(4);
        writer.Write(1);
        writer.Write("data"u8);
        writer.Write(8);
        writer.Write((short)8000);
        writer.Write((short)8000);
        writer.Write((short)8000);
        writer.Write((short)8000);
    }

    Pcm16SoundBuffer pcm = WavPcmDecoder.DecodeNative(wav.ToArray());
    Assert(pcm.FrameCount == 2, "PCM frame count comes from the data chunk.");
    Mount(manager, "sounds", new CompiledResource("SOUND", "sound", "wind.sound", 1, wav.ToArray()));
    SoundInstance voice;
    using (ResourceLease<SoundClip> lease = manager.Get<SoundClip>(new ResourceId("sounds", "SOUND")).Load())
    {
        voice = lease.Value.CreateInstance();
        Assert(voice != null && voice.Play(true));
        float[] samples = new float[4];
        device.Sources.Single().MixInto(samples, 2);
        Assert(samples.Any(value => value > 0), "Decoded PCM must reach the device mixer.");
    }

    Assert(voice.IsReleased() && device.Sources.Count == 0);
    manager.Unmount("sounds");

    using TestApp app = new(new HeadlessGraphicsDriver(new TestHost()), device);
    Mount(app.Resources, "sounds", new CompiledResource("SOUND", "sound", "wind.sound", 1, wav.ToArray()));
    ReusableSoundTests.Run(app.Resources.Get<SoundClip>(new ResourceId("sounds", "SOUND")), device, app);
}

// Generated with FFmpeg: -f lavfi -i sine=frequency=440:sample_rate=48000:duration=0.137 -ac 2 -c:a adpcm_ms
static byte[] ReadMsAdpcmSine() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "audio", "ms-adpcm-sine.wav"));

static void MsAdpcmFactFrames()
{
    byte[] wav = ReadMsAdpcmSine();
    Pcm16SoundBuffer native = WavPcmDecoder.DecodeNative(wav);
    Pcm16SoundBuffer stereo = WavPcmDecoder.Decode(wav, new AudioFormat(48000, 2));
    Assert(native.FrameCount == 6576 && stereo.Samples.SequenceEqual(native.Samples), "Both decoders must return the 6576 declared stereo frames.");

    Pcm16SoundBuffer upsampled = WavPcmDecoder.Decode(wav, new AudioFormat(96000, 2));
    Assert(upsampled.FrameCount == 13152, "Upsampling must use the declared source length.");
    Assert(upsampled.Samples[^2..].SequenceEqual(native.Samples[^2..]), "The final interpolated frame must hold the last valid sample on each channel.");
}

static void MsAdpcmLegacyFrames()
{
    byte[] wav = ReadMsAdpcmSine();
    int factOffset = wav.AsSpan().IndexOf("fact"u8);
    foreach (uint frameCount in new[] { 0u, uint.MaxValue })
    {
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(factOffset + 8), frameCount);
        Pcm16SoundBuffer decoded = WavPcmDecoder.DecodeNative(wav);
        Assert(decoded.FrameCount == 7084, "An unusable fact length must preserve all seven decoded blocks.");
    }

    "JUNK"u8.CopyTo(wav.AsSpan(factOffset));
    Pcm16SoundBuffer legacy = WavPcmDecoder.DecodeNative(wav);
    Assert(legacy.FrameCount == 7084, "Without fact, the seven blocks yield 1012 frames each.");
}

static void MusicLifetime()
{
    TestAudioDevice device = new();
    using AudioService audio = new(device);
    using ResourceManager manager = Manager();
    manager.Register(new MusicResourceLoader(audio));
    using MemoryStream wav = new();
    using (BinaryWriter writer = new(wav, Encoding.UTF8, true))
    {
        writer.Write("RIFF"u8);
        writer.Write(44);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)2);
        writer.Write(44100);
        writer.Write(176400);
        writer.Write((short)4);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(8);
        for (int sample = 0; sample < 4; sample++)
        {
            writer.Write((short)12000);
        }
    }

    Mount(manager, "music", new CompiledResource("Theme", "music", "wind.music", 1, wav.ToArray(), new Dictionary<string, string> { ["extension"] = ".wav" }));
    MusicTrack track;
    using (ResourceLease<MusicTrack> lease = manager.Get<MusicTrack>(new ResourceId("music", "Theme")).Load())
    {
        track = lease.Value;
        track.Play();
        Assert(track.IsPlaying && track.CanSeek && track.Duration > TimeSpan.Zero, "Playing sample supports time-based transport.");
        Assert(track.TrackerPosition == null, "Sampled audio has no tracker order or row.");
        track.SetVolumeLimit(0.8);
        track.SetVolume(0.7);
        track.FadeOut(0.1);
        track.FadeIn(0.1);
        track.SetVolume(0.7);
        track.Pause();
        Assert(track.IsPaused && !track.IsPlaying, "Paused sample reports its transport state.");
        track.Resume();
        Assert(track.IsPlaying && track.TrySeek(TimeSpan.Zero), "Resume and seek through the resource handle.");
        float[] samples = new float[16];
        foreach (IPcmSource source in device.Sources)
        {
            source.MixInto(samples, 8);
        }

        Assert(samples.All(sample => sample > 0), "Resource music should loop and produce PCM without a file path.");
        Throws<InvalidOperationException>(() => manager.Unmount("music"));
    }

    Assert(device.Sources.Count == 0, "Unloading music must unregister playback before releasing resource bytes.");
    Throws<ObjectDisposedException>(() => track.Play());
    manager.Unmount("music");
}

static void PolygonAllocation()
{
    using var driver = TestGraphics.Create(new TestHost());
    using TestApp app = new(driver);
    app.Initialize();
    app.Resize(32, 32, 32, 32);
    using var surface = app.Render.BorrowGraphics();
    DrawingContext graphics = surface.Graphics;
    graphics.SetClipRect(0, 0, 32, 32);
    graphics.Color = Color.White;
    Point[] points = [new(1, 1), new(8, 1), new(4, 4), new(8, 8), new(1, 8)];
    void Draw() => graphics.PolyFill(points, points.Length, false);
    for (int i = 0; i < 512; i++) Draw();
    driver.EndFrame(); // Warm up the first batch upload and pipeline bind as well.
    long before = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 4096; i++) Draw();
    long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
    Console.WriteLine($"Concave polygon tessellation and draws: {bytes} B, 512 warmup, 4096 samples, thread {Environment.CurrentManagedThreadId}.");
    Assert(driver.ReadFrame()[2 * 32 + 2] != 0 && driver.ReadFrame()[4 * 32 + 7] == 0, "Concave polygon produced the wrong pixels.");
    Assert(bytes == 0, "Small polygon tessellation allocated managed memory.");
}

static void FontCultures()
{
    using IGraphicsDriver driver = TestGraphics.Create(new TestHost());
    using TestApp app = new(driver);
    app.Initialize();
    TrueTypeFont font = app.Fonts.Create(20);
    TrueTypeFont fixedChinese = app.Fonts.Create(20, culture: "zh-CN");
    using DeviceImage surface = driver.CreateRenderTarget(160, 48);
    DrawingContext graphics = surface.GetGraphics(app.Render);
    graphics.Color = Color.White;
    int[] Render(Font selected)
    {
        graphics.Clear(Color.Transparent);
        graphics.Font = selected;
        graphics.DrawString("骨直令", 2, 35);
        return driver.ReadArgb(surface);
    }

    int[] chinese = Render(font);
    app.Localization.SetCulture("ja-JP");
    Assert(!chinese.SequenceEqual(Render(font)), "Changing culture must update existing font faces.");
    Assert(chinese.SequenceEqual(Render(fixedChinese)), "An explicit font culture must remain fixed.");
    foreach (string culture in new[]
    {
        "ko-KR",
        "zh-TW",
        "zh-HK",
        "zh-CN"
    }

    )
    {
        app.Localization.SetCulture(culture);
        Assert(font.StringWidth("中文 日本語 한글 😀 ⚽") > 0);
    }

    Assert(chinese.SequenceEqual(Render(font)));
}

static void UnloadFailures()
{
    using ResourceManager manager = Manager();
    manager.Register(new FaultyLoader());
    Mount(manager, "fault", Data("ROOT", "fault:CHILD", "test.fault"), Data("CHILD", "", "test.fault"));
    ResourceLease<FaultyAsset> lease = manager.Get<FaultyAsset>(new ResourceId("fault", "ROOT")).Load();
    Throws<AggregateException>(lease.Dispose);
    manager.Unmount("fault");
}

static void EffectTargetFallback()
{
    var shaders = new WindFxShader[]
    {
        new() { Backend = "test", Format = "source", Stage = WindFxShaderStage.Vertex, EntryPoint = "vs", Data = new byte[] { 1 } },
        new() { Backend = "test", Format = "source", Stage = WindFxShaderStage.Fragment, EntryPoint = "ps", Data = new byte[] { 2 } }
    };
    var shader = new WindFxPass { Name = "Shader", Shaders = shaders };
    var fixedPass = new WindFxPass { Name = "Fixed" };
    using var definition = new RenderEffectDefinition();
    Assert(definition.LoadFromMemory(WindFxDocument.Write(new()
    {
        Name = "TargetFallback",
        Techniques =
        [
            new() { Name = "Default", Passes = [shader, shader], Fallback = "Basic" },
            new() { Name = "Basic", Passes = [fixedPass] },
            new() { Name = "Cycle", Passes = [shader], Fallback = "Cycle" }
        ]
    })));
    var device = new EffectTargetDevice();
    var effect = device.GetEffect(definition);
    void RunPasses(int expectedCount, string expectedName)
    {
        int count = effect.Begin(out var handle, RenderTargetBinding.Screen);
        Assert(count == expectedCount && effect.GetCurrentTechniqueName() == expectedName);
        for (int i = 0; i < count; i++)
        {
            effect.BeginPass(handle, i);
            effect.EndPass(handle, i);
        }
        effect.End(handle);
    }
    RunPasses(1, "Basic");
    Assert(effect.IsTechniqueSupported("Default") && effect.GetCurrentTechniqueName() == "Default");
    device.Accept = true;
    RunPasses(2, "Default");
    Assert(device.Programs.Count == 1);
    device.Accept = false;
    effect.SetCurrentTechnique("Cycle");
    RunPasses(1, "");
    effect.Dispose();
    Assert(device.Programs.Count == 0);
}

static void IntegerEffectConstants()
{
    WindFxParameter[] inputs =
    [
        new() { Name = "Strength", Type = WindFxParameterType.Float, DefaultValue = [.5f] },
        new() { Name = "Transform", Type = WindFxParameterType.Matrix4x4 },
        new() { Name = "Bias", Type = WindFxParameterType.Vector2, DefaultValue = [.25f, .75f] },
        new() { Name = "Iterations", Type = WindFxParameterType.Int, DefaultValue = [3] },
        new() { Name = "Offset", Type = WindFxParameterType.Int, DefaultValue = [-1] }
    ];
    var native = new RenderEffectParameterBlock(inputs, nativeIntegers: true);
    native.CreateSnapshot(out var before);
    Assert(before[0] == .5f && before[20] == .25f && before[21] == .75f);
    Assert(BitConverter.SingleToInt32Bits(before[22]) == 3 && BitConverter.SingleToInt32Bits(before[23]) == -1);
    native.SetParameter("Iterations", [6]);
    native.CreateSnapshot(out var after);
    Assert(BitConverter.SingleToInt32Bits(after[22]) == 6 && BitConverter.SingleToInt32Bits(before[22]) == 3);
    Assert(native.Constants.Span[22] == 6 && native.Values["Iterations"][0] == 6);

    foreach (int id in new[] { 16777217, -16777217, int.MaxValue, int.MinValue, int.MinValue + 1, -2, -1 })
    {
        native.SetInt("Iterations", id);
        native.CreateSnapshot(out var bits);
        Assert(BitConverter.SingleToInt32Bits(bits[22]) == id && RenderEffectParameterBlock.IntegerBits(bits[22]) == id);
    }
    native.SetParameter("Iterations", [9]);
    native.CreateSnapshot(out var reset);
    Assert(BitConverter.SingleToInt32Bits(reset[22]) == 9);
    var numeric = new RenderEffectParameterBlock(inputs);
    numeric.CreateSnapshot(out var plain);
    Assert(plain[22] == 3 && plain[23] == -1);
}

static void Direct3DVariants(WindFxDocument effect)
{
    const string path = "SpineTwoColor.windfx";
    var document = WindEngine.Build.Shaders.WindFxDocument.Read(WindFxDocument.Write(effect));
    var ten = WindEngine.Build.Shaders.WindFxResourceCompiler.SelectTarget("D3D10")!;
    var eleven = WindEngine.Build.Shaders.WindFxResourceCompiler.SelectTarget("d3d11")!;
    var twelve = WindEngine.Build.Shaders.WindFxResourceCompiler.SelectTarget("d3d12")!;
    ten.ValidateDocument(document, path);
    eleven.ValidateDocument(document, path);
    twelve.ValidateDocument(document, path);

    var programs = document.Techniques.Single().Passes.Single().Shaders
        .Where(s => s.Stage == WindEngine.Build.Shaders.WindFxShaderStage.Vertex && s.Backend.StartsWith("d3d1"))
        .ToDictionary(s => s.Profile);
    var downlevel = programs["sm_4_0_level_9_1"];
    var sm4 = programs["sm_4_0"];
    var sm5 = programs["sm_5_0"];
    var sm6 = programs["sm_6_0"];
    ten.ValidateVariants([sm4 with { Profile = "" }], path);
    Throws<InvalidDataException>(() => ten.ValidateVariants([downlevel with { Profile = "sm_4_0" }], path));
    Throws<InvalidDataException>(() => ten.ValidateVariants([sm5 with { Backend = "d3d10", Profile = "sm_4_0" }], path));
    Throws<InvalidDataException>(() => eleven.ValidateVariants([sm6 with { Backend = "d3d11" }], path));
    Throws<InvalidDataException>(() => twelve.ValidateVariants([sm4 with { Backend = "d3d12" }], path));
    Throws<InvalidDataException>(() => twelve.ValidateVariants([sm6 with { Data = sm6.Data[..32] }], path));
    Throws<InvalidDataException>(() => twelve.ValidateVariants([sm5 with { Stage = WindEngine.Build.Shaders.WindFxShaderStage.Fragment }], path));
}

static void SpineShader()
{
    IGraphicsDriver driver = TestGraphics.Create(new TestHost());
    using TestApp app = new(driver);
    SpineModule.Register(app);
    app.Initialize();
    ResourceLease<RenderEffectDefinition> lease = new SpineResources(app.Resources).TwoColor.Load();
    RenderEffectDefinition definition = lease.Value;
    HashSet<string> backends = definition.WindFx.Techniques.SelectMany(technique => technique.Passes).SelectMany(pass => pass.FragmentShaders).SelectMany(shader => shader.Backend.Split(',')).ToHashSet();
    foreach (string backend in new[]
    {
        "d3d9",
        "d3d10",
        "d3d11",
        "d3d12",
        "opengl",
        "opengles",
        "vulkan",
        "sdlgpu",
        "metal",
        "webgl",
        "webgpu",
        "deko3d"
    }

    )
    {
        Assert(backends.Contains(backend), "Missing Spine shader: " + backend);
    }

    Direct3DVariants(definition.WindFx);
    var twoColor = definition.WindFx.Techniques.Single(t => t.Name == "Default").Passes.Single(p => p.Name == "TwoColor");
    foreach (var stage in new[] { WindFxShaderStage.Vertex, WindFxShaderStage.Fragment })
    {
        var formats = twoColor.Shaders.Where(s => s.Backend == "sdlgpu" && s.Stage == stage).Select(s => s.Format).ToHashSet();
        Assert(formats.SetEquals(["spirv", "dxil", "msl"]), $"Incomplete SDL GPU {stage} variants in Spine.");
    }

    RenderEffect effect = driver.RenderDevice.GetEffect(definition);
    DrawingContext graphics = app.Render.CreateGraphics();
    using DeviceImage texture = driver.CreateImage(1, 1);
    driver.SetImageData(texture, [unchecked((int)0xFF000000)]);
    driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
    graphics.Clear(Color.Transparent);
    effect.SetColor("DarkColor", new Color(255, 0, 0));
    using (RenderEffectAutoState state = new(graphics, effect))
    {
        Assert(!state.IsDone, "The device must select the compiled Spine shader.");
        graphics.DrawImage(texture, new Rect(0, 0, 8, 8), new Rect(0, 0, 1, 1));
    }

    Assert(driver.ReadFrame()[3 * 32 + 3] == unchecked((int)0xFFFF0000), "Black texels should receive the dark tint.");
    graphics.DrawImage(texture, new Rect(8, 0, 8, 8), new Rect(0, 0, 1, 1));
    driver.EndFrame();
    Assert(driver.ReadFrame()[3 * 32 + 10] == unchecked((int)0xFF000000), "Ending a pass must restore ordinary drawing.");
    lease.Dispose();
    Assert(definition.IsDisposed);
    Throws<ObjectDisposedException>(() => effect.SetColor("DarkColor", Color.White));
    Throws<ObjectDisposedException>(() => driver.RenderDevice.GetEffect(definition));
    app.Resources.Unmount("wind.spine");
}

sealed class EffectTargetDevice : TriangleBatchRenderDevice
{
    internal bool Accept;
    public override bool SupportsRenderEffects => true;
    public override string RenderEffectBackend => "test";
    internal override bool CanBindRenderEffectPass(RenderEffectPass pass) => Accept;
    public override void Clear(Color color) => throw new NotSupportedException();
    protected override void SubmitTriangles(Image texture, Span<WindEngine.Graphics.Geometry.TriangleVertices> vertices,
        int count, Color color, int mode, float tx, float ty, bool blend) => throw new NotSupportedException();
}

sealed class FaultyAsset;
sealed class FaultyLoader : IResourceLoader<FaultyAsset>
{
    public string Type => "test.fault";
    public int FormatVersion => 1;

    public FaultyAsset Load(ResourceLoadContext context, ResourcePayload payload)
    {
        string child = Encoding.UTF8.GetString(payload.Bytes.Span);
        if (child.Length > 0)
        {
            context.Require<FaultyAsset>(ResourceId.Parse(child));
        }

        return new FaultyAsset();
    }

    public void Unload(FaultyAsset asset) => throw new InvalidOperationException("Intentional unload failure.");
}

sealed class TestAudioDevice : IAudioDevice
{
    public HashSet<IPcmSource> Sources { get; } = new();
    public AudioFormat MixFormat => new(44100, 2);

    public bool FailRegistration { get; set; }
    public void RegisterSource(IPcmSource source, AudioBus bus)
    {
        Sources.Add(source);
        if (FailRegistration) throw new IOException("Failed after registration.");
    }
    public void UnregisterSource(IPcmSource source, AudioBus bus) => Sources.Remove(source);
    public void WithAudioLock(AudioBus bus, Action action) => action();
    public bool TryWithAudioLock(AudioBus bus, Action action)
    {
        action();
        return true;
    }

    public void DiscardBufferedAudio(AudioBus bus)
    {
    }

    public int Pumps { get; private set; }
    public void PumpAudio() => Pumps++;

}

sealed record Dependent(BinaryResource Data);
sealed class DependentLoader : IResourceLoader<Dependent>
{
    public string Type => "test.dependent";
    public int FormatVersion => 1;

    public Dependent Load(ResourceLoadContext context, ResourcePayload payload) => new(context.Require<BinaryResource>(ResourceId.Parse(Encoding.UTF8.GetString(payload.Bytes.Span))));
}

sealed class Cyclic;
sealed class CyclicLoader : IResourceLoader<Cyclic>
{
    public string Type => "test.cycle";
    public int FormatVersion => 1;

    public Cyclic Load(ResourceLoadContext context, ResourcePayload payload) => context.Require<Cyclic>(ResourceId.Parse(Encoding.UTF8.GetString(payload.Bytes.Span)));
}
