using System.Numerics;
using WindEngine.Fonts;
using WindEngine.Fonts.OpenType;
using WindEngine.Text.Shaping.Scripts;

namespace WindEngine.Text.Shaping.OpenType;

[Flags]
internal enum KhmerForm : byte { None = 0, Base = 1, PostBase = 2, PreBase = 4, AfterRo = 8 }

internal sealed class ShapedGlyph(int id, int scalar, int start, int end)
{
    internal int Id = id, Scalar = scalar, Start = start, End = end;
    internal int Syllable;
    internal KhmerForm KhmerForm;
    internal SinhalaPart SinhalaForm;
    internal IndicPosition IndicPosition;
    internal IndicForm IndicForm;
    internal KannadaPosition KannadaPosition;
    internal KannadaForm KannadaForm;
    internal TeluguPosition TeluguPosition;
    internal TeluguForm TeluguForm;
    internal IndicSyllableMask IndicSyllableMask;
    internal IndicSyllables.IndicSyllablePosition IndicSyllablePosition;
    internal int IndicSyllableInputId;
    internal string ShapingForm;
    internal bool UnicodeMirrored;
    internal bool HasVariationSelector;
    internal bool FollowsHiddenJoiner, TransparentCgj;
    internal bool RephCandidate, Substituted;
    internal object ExpansionSource;
    internal int ExpansionIndex;
    internal bool Multiplied => ExpansionSource != null;
    internal float Advance, X, Y;
    // ValueRecord advance is positive down; Y placement is positive up.
    internal float VerticalAdjustment;
    internal float? BitmapVerticalAdvance;
    internal bool UsesVerticalBitmap => BitmapVerticalAdvance.HasValue;
    internal (float X, float Y)? BitmapVerticalOrigin;
    internal float VerticalOriginX => BitmapVerticalOrigin?.X ?? Advance / 2;
    internal bool HasVerticalCursive;
    // Cursive exit anchors can replace the nominal vertical advance.
    internal float? VerticalCursiveAdvance;
    // The X contribution from the rest of the cursive attachment chain.
    internal float VerticalCursiveOffset;
    internal ShapedGlyph AttachedTo;
    internal ShapedGlyph HangulToneBase;
    internal ShapedGlyph LigatureOwner;
    internal int LigatureComponent, ComponentCount = 1;
    internal int PendingContextStart = int.MaxValue;
    internal int BeforeVerticalId = -1;
    internal bool HasVerticalAlternate => BeforeVerticalId >= 0 && Id != 0 && Id != BeforeVerticalId;
}

internal sealed partial class OpenTypeShaper
{
    private readonly FontTable table, lookups, features, lang, classes, attachmentClasses, markSets;
    private readonly bool positioning;
    private readonly bool vertical;
    private readonly bool sinhala;
    private readonly OpenTypeTables font;
    private readonly float pixelsPerEm;
    private readonly FontFeatureSettings settings;
    private HashSet<string> applied;
    private readonly TextFeatureSlice ranges;
    private Feature currentFeature;
    private List<Feature> sharedFeatures;
    private bool manualMarkJoiners, automaticJoinerInputs;
    private Predicate<ShapedGlyph> inputFilter;
    private readonly List<ShapedGlyph> glyphs;
    private readonly int maxGlyphs;
    private int remaining;
    internal string RequiredFeature { get; }
    internal string SelectedScript { get; }
    internal bool WithinSyllable { get; set; }
    internal bool RecordSubstitutions { get; set; }
    internal int? ContextualJoinerGlyph { get; set; }
    internal bool AutomaticJoinerInputs { get; set; }
    internal int? ContextualNonJoinerGlyph { get; set; }
    internal int? TransparentCgjGlyph { get; set; }
    private bool requiredApplied;

    internal OpenTypeShaper(OpenTypeTables font, string script, string language, bool positioning, List<ShapedGlyph> glyphs,
        FontFeatureSettings settings = null, float pixelsPerEm = 0, TextFeatureSlice ranges = default, bool vertical = false)
    {
        this.settings = settings;
        this.ranges = ranges;
        this.font = font;
        this.pixelsPerEm = pixelsPerEm;
        this.positioning = positioning;
        this.vertical = vertical;
        sinhala = !positioning && script == "sinh";
        this.glyphs = glyphs;
        table = font[positioning ? "GPOS" : "GSUB"];
        maxGlyphs = checked(64 + glyphs.Count * 32);
        remaining = checked(4096 + glyphs.Count * 2048);
        var gdef = font["GDEF"];
        if (!gdef.Empty)
        {
            classes = gdef.Offset(4);
            attachmentClasses = gdef.Offset(10);
            if (gdef.U16(2) >= 2) markSets = gdef.Offset(12);
        }
        if (table.Empty) return;
        var scripts = table.Offset(4);
        script = OpenTypeTables.IndicTableScript(scripts, script);
        string selectedScript;
        var selected = SelectScript(script);
        if (selected.Empty && script == "mym2") selected = SelectScript("mymr");
        if (selected.Empty) selected = SelectScript("DFLT");
        if (selected.Empty && (settings != null || !ranges.Empty) && script == "DFLT") selected = SelectScript("latn");
        if (selected.Empty) return;
        SelectedScript = selectedScript;
        if (language != null)
        {
            int count = selected.U16(2);
            for (int at = 0; at + 4 <= language.Length && lang.Empty; at += 4)
            {
                uint tag = OpenTypeTables.Tag(language.AsSpan(at, 4));
                for (int i = 0; i < count; i++)
                    if (selected.Tag(4 + 6 * i) == tag) { lang = selected.Offset(8 + 6 * i); break; }
            }
        }
        if (lang.Empty) lang = selected.Offset(0);
        features = table.Offset(6);
        lookups = table.Offset(8);
        if (!lang.Empty && lang.U16(2) < features.U16(0))
            RequiredFeature = System.Text.Encoding.ASCII.GetString(features.Bytes.Span.Slice(2 + 6 * lang.U16(2), 4));

        FontTable SelectScript(string tag)
        {
            selectedScript = tag;
            return scripts.Record(OpenTypeTables.Tag(tag));
        }
    }

    private readonly record struct Feature(string Tag, int Value, bool Required)
    {
        internal bool AppliesTo(ShapedGlyph glyph) => Tag switch
        {
            "isol" or "init" or "medi" or "fina" or "fin2" or "fin3" or "med2" or "ljmo" or "vjmo" or "tjmo" => glyph.ShapingForm == Tag,
            "pref" when glyph.KhmerForm != KhmerForm.None => (glyph.KhmerForm & KhmerForm.PreBase) != 0,
            "blwf" or "abvf" or "pstf" when glyph.KhmerForm != KhmerForm.None => (glyph.KhmerForm & KhmerForm.PostBase) != 0,
            "cfar" when glyph.KhmerForm != KhmerForm.None => (glyph.KhmerForm & KhmerForm.AfterRo) != 0,
            _ => true
        };
    }

    private sealed class Stage(bool trackFeatures, string[] syllableFeatures = null, string manualJoinerFeature = null)
    {
        private readonly SortedSet<int> indices = [];
        private readonly Dictionary<int, List<Feature>> sources = trackFeatures ? new() : null;

        internal void Add(int index, Feature feature)
        {
            indices.Add(index);
            if (sources == null) return;
            if (!sources.TryGetValue(index, out var list)) sources[index] = list = [];
            if (!list.Contains(feature)) list.Add(feature);
        }

        internal void Run(OpenTypeShaper shaper)
        {
            bool withinSyllable = shaper.WithinSyllable;
            foreach (int index in indices)
            {
                var features = sources?[index];
                if (syllableFeatures != null) shaper.WithinSyllable = features.Any(f => syllableFeatures.Contains(f.Tag));
                bool autoJoiners = shaper.AutomaticJoinerInputs && (manualJoinerFeature == null || !features.Exists(f => f.Tag == manualJoinerFeature));
                shaper.ApplyLookup(shaper.Lookup(index), new(null, 1, false), null, features, autoJoiners);
            }
            shaper.WithinSyllable = withinSyllable;
            indices.Clear();
            sources?.Clear();
        }
    }

    internal bool ApplyPositioning(Func<int, int> verticalOrigin = null, bool rightToLeft = false)
    {
        if (lang.Empty) return false;
        this.verticalOrigin = verticalOrigin;
        horizontalRtl = rightToLeft;
        var stage = new Stage(!ranges.Empty || glyphs.Any(static glyph => glyph.FollowsHiddenJoiner));
        bool kern = Schedule(vertical ? "vkrn" : "kern", stage);
        foreach (string feature in PositioningFeatures) Schedule(feature, stage);
        ScheduleRequested(stage);
        stage.Run(this);
        FinishCursive();
        return kern;
    }

    private static readonly string[] PositioningFeatures = ["dist", "abvm", "blwm", "curs", "mark", "mkmk"];

    internal void ApplyJoiningLigatures()
    {
        if (lang.Empty) return;
        var stage = new Stage(settings != null || !ranges.Empty);
        Schedule("rlig", stage);
        Schedule("calt", stage);
        if (!Schedule("rclt", stage)) stage.Run(this);
        Schedule("liga", stage);
        Schedule("clig", stage);
        stage.Run(this);
    }

    internal void ApplyJoiningStage()
    {
        if (lang.Empty) return;
        var stage = new Stage(true);
        foreach (string form in JoiningForms) Schedule(form, stage);
        stage.Run(this);
    }

    private static readonly string[] JoiningForms = ["isol", "init", "medi", "fina"];

    internal void ApplyRequested()
    {
        ScheduleRequested(null);
        if (positioning) FinishCursive();
    }

    internal void ApplyMaskedStage(string[] tags, string manualJoinerFeature = null)
    {
        if (lang.Empty) return;
        var stage = new Stage(true, manualJoinerFeature: manualJoinerFeature);
        foreach (string tag in tags) Schedule(tag, stage);
        stage.Run(this);
    }

    internal void ApplyPresentation(string[] forms, string[] common, bool constrainForms = false)
    {
        if (lang.Empty) return;
        var stage = new Stage(settings != null || !ranges.Empty || constrainForms, constrainForms ? forms : null);
        foreach (string feature in forms) Schedule(feature, stage);
        foreach (string feature in common) Schedule(feature, stage);
        ScheduleRequested(stage);
        stage.Run(this);
    }

    private void ScheduleRequested(Stage stage)
    {
        if (lang.Empty) return;
        if (RequiredFeature != null && !requiredApplied && (positioning || RequiredFeature is not ("vert" or "vrt2")))
            Schedule(RequiredFeature, stage);
        void Request(string tag)
        {
            if (tag is not ("vert" or "vrt2") && applied?.Contains(tag) != true)
                Schedule(tag, stage, defaultEnabled: false);
        }
        if (settings != null)
            foreach (var (tag, value) in settings.Entries)
                if (value > 0) Request(tag);
        foreach (var range in BclCompat.ReadOnlyItems(ranges.Entries))
            if (range.Value > 0 && ranges.Includes(range.Tag)) Request(range.Tag);
    }

    internal bool Apply(string name, Predicate<ShapedGlyph> include = null, bool constrainInput = false)
    {
        inputFilter = constrainInput ? include : null;
        try { return Schedule(name, null, include); }
        finally { inputFilter = null; }
    }

    private bool Schedule(string name, Stage stage, Predicate<ShapedGlyph> include = null, bool defaultEnabled = true)
    {
        if (lang.Empty) return false;
        int? setting = settings?.Number(name);
        bool scoped = ranges.Includes(name);
        var source = new Feature(name, setting ?? (defaultEnabled ? 1 : 0), name == RequiredFeature);
        if (source.Value == 0 && !scoped && !source.Required) return false;
        if (setting.HasValue || scoped) (applied ??= []).Add(name);
        uint tag = OpenTypeTables.Tag(name);
        bool found = false;
        for (int i = -1; i < lang.U16(4); i++)
        {
            int index = i < 0 ? lang.U16(2) : lang.U16(6 + i * 2);
            if (index == 0xffff || index >= features.U16(0) || features.Tag(2 + 6 * index) != tag) continue;
            if (index == lang.U16(2))
            {
                if (requiredApplied) { found = true; continue; }
                requiredApplied = true;
            }
            else if (setting == 0 && !scoped) continue;
            var feature = font.Feature(features, index, positioning);
            for (int k = 0; k < feature.U16(2); k++)
            {
                int lookup = feature.U16(4 + k * 2);
                if (stage == null) ApplyLookup(Lookup(lookup), source, include);
                else stage.Add(lookup, source);
            }
            found = true;
        }
        return found;
    }

    private int FeatureValue(ShapedGlyph glyph, bool checkForm)
    {
        int Value(Feature feature)
        {
            if (checkForm && !feature.AppliesTo(glyph)) return 0;
            if (sinhala && feature.Tag == "rphf" && !glyph.RephCandidate) return 0;
            int value = ranges.Value(feature.Tag, glyph.Start, feature.Value);
            return feature.Required ? Math.Max(1, value) : value;
        }
        if (sharedFeatures == null) return Value(currentFeature);
        int result = 0;
        foreach (var feature in sharedFeatures)
        {
            int value = Value(feature);
            if (value > 1) return value;
            result |= value;
        }
        return result;
    }

    private bool InputEnabled(int index) => (inputFilter == null || inputFilter(glyphs[index])) &&
        (ranges.Empty && (!sinhala || currentFeature.Tag != "rphf") || FeatureValue(glyphs[index], false) > 0);

    private void ApplyLookup(FontTable lookup, Feature feature, Predicate<ShapedGlyph> include, List<Feature> sources = null,
        bool autoJoiners = true)
    {
        if (lookup.Empty) return;
        currentFeature = feature;
        sharedFeatures = sources;
        automaticJoinerInputs = autoJoiners && AutomaticJoinerInputs;
        manualMarkJoiners = positioning && sources?.Exists(static source => source.Tag is "mark" or "mkmk") == true;
        bool reverse = !positioning && lookup.U16(0) == 8;
        for (int j = reverse ? glyphs.Count - 1 : 0; j >= 0 && j < glyphs.Count;)
        {
            int consumed = 1;
            if ((include == null || include(glyphs[j])) && FeatureValue(glyphs[j], true) > 0)
                ApplyAt(lookup, j, 0, out consumed);
            j += reverse ? -1 : consumed;
        }
    }

    private FontTable Lookup(int index) => index < lookups.U16(0) ? lookups.Offset(2 + 2 * index) : default;
    private bool Ignored(FontTable lookup, int i, bool includeTransparentCgj = false)
    {
        var input = glyphs[i];
        if (!includeTransparentCgj && IsTransparentCgj(input)) return true;
        int flags = lookup.U16(2), glyph = input.Id;
        if (flags == 0) return false;
        int kind = classes.Class(glyph);
        if (kind is >= 1 and <= 3 && (flags & (1 << kind)) != 0) return true;
        if (kind != 3) return false;
        if ((flags & 16) != 0 && !markSets.Empty)
        {
            int set = lookup.U16(6 + 2 * lookup.U16(4));
            if (set < markSets.U16(2))
                return markSets.Slice(markSets.U32(4 + 4 * set)).Coverage(glyph) < 0;
        }
        return flags >> 8 != 0 && attachmentClasses.Class(glyph) != flags >> 8;
    }

    private int Step(FontTable lookup, int i, int direction, bool includeTransparentCgj = false)
    {
        int syllable = WithinSyllable ? glyphs[i].Syllable : 0;
        do
        {
            i += direction;
            if ((uint)i >= glyphs.Count) break;
            if (WithinSyllable && glyphs[i].Syllable != syllable) return direction > 0 ? glyphs.Count : -1;
        } while (Ignored(lookup, i, includeTransparentCgj));
        return i;
    }

    private int StepContext(FontTable lookup, int index, int direction, Func<int, bool> matches)
    {
        do index = Step(lookup, index, direction, includeTransparentCgj: true);
        while ((uint)index < glyphs.Count &&
            (IsContextualJoiner(glyphs[index]) || IsTransparentCgj(glyphs[index])) && !matches(index));
        return index;
    }

    private int StepInput(FontTable lookup, int index, Func<int, bool> matches, ref HashSet<ShapedGlyph> skipped)
    {
        index = Step(lookup, index, 1, includeTransparentCgj: true);
        while ((uint)index < glyphs.Count && IsOptionalInput(glyphs[index]) && !matches(index))
        {
            // Keep skipped controls available to later lookups.
            (skipped ??= []).Add(glyphs[index]);
            index = Step(lookup, index, 1, includeTransparentCgj: true);
        }
        return index;
    }

    private bool HasOptionalInput => automaticJoinerInputs || TransparentCgjGlyph.HasValue;

    private bool IsOptionalInput(ShapedGlyph glyph) => IsTransparentCgj(glyph) ||
        automaticJoinerInputs && glyph.Scalar == 0x200d && glyph.Id == ContextualJoinerGlyph;

    private bool IsTransparentCgj(ShapedGlyph glyph) => glyph.TransparentCgj && glyph.Id == TransparentCgjGlyph;

    private bool IsContextualJoiner(ShapedGlyph glyph) =>
        glyph.Scalar == 0x200d && glyph.Id == ContextualJoinerGlyph ||
        glyph.Scalar == 0x200c && glyph.Id == ContextualNonJoinerGlyph;

    // A rule that reaches the run boundary can change the advance of an already
    // measured prefix when the line fitter adds more graphemes.
    private void RecordPendingContext(int cursor, ShapedGlyph glyph)
    {
        if (cursor == glyphs.Count && (!WithinSyllable || glyphs[^1].Syllable == glyph.Syllable))
            glyph.PendingContextStart = Math.Min(glyph.PendingContextStart, glyph.Start);
    }

    private bool ApplyAt(FontTable lookup, int i, int depth, out int consumed)
    {
        consumed = 1;
        if (lookup.Empty || (uint)i >= glyphs.Count || Ignored(lookup, i, includeTransparentCgj: true)) return false;
        if (depth > 16 || --remaining < 0 || glyphs.Count > maxGlyphs)
            throw new InvalidDataException("OpenType lookup expansion or recursion limit exceeded.");
        for (int k = 0; k < lookup.U16(4); k++)
        {
            int type = lookup.U16(0);
            var sub = lookup.Offset(6 + 2 * k);
            if (sub.Empty) continue;
            if (type == (positioning ? 9 : 7))
            {
                type = sub.U16(2);
                sub = sub.Slice(sub.U32(4));
            }
            if (type == (positioning ? 7 : 5) || type == (positioning ? 8 : 6))
            {
                if (Context(lookup, sub, i, type == (positioning ? 8 : 6), depth, out consumed)) return true;
            }
            else if (positioning)
            {
                if (Position(lookup, sub, type, i, out consumed)) return true;
            }
            else if (Substitute(lookup, sub, type, i, out consumed))
            {
                if (RecordSubstitutions && consumed != 0) glyphs[i].Substituted = true;
                return true;
            }
        }
        return false;
    }

    private bool CanLigateInput(FontTable lookup, ShapedGlyph first, int start, ShapedGlyph next)
    {
        var owner = first.LigatureOwner;
        if (owner == null) return next.LigatureOwner == null || next.LigatureOwner == first;
        if (next.LigatureOwner == owner && next.LigatureComponent == first.LigatureComponent) return true;

        // A lookup can only cross ligature components if it also filters their base.
        for (int i = start - 1; i >= 0; i--)
        {
            var prior = glyphs[i];
            if (prior == owner) return Ignored(lookup, i, includeTransparentCgj: true);
            if (prior.LigatureOwner != owner) break;
        }
        return false;
    }

    private bool Substitute(FontTable lookup, FontTable sub, int type, int i, out int consumed)
    {
        consumed = 1;
        var current = glyphs[i];
        int coverage = sub.Offset(2).Coverage(current.Id);
        if (coverage < 0) return false;
        switch (type)
        {
            case 1:
                current.Id = sub.U16(0) == 1 ? (current.Id + sub.I16(4)) & 65535 : sub.U16(6 + coverage * 2);
                return true;
            case 3:
            {
                var choices = sub.Offset(6 + 2 * coverage);
                int alternate = FeatureValue(current, false);
                if (alternate == 0 || alternate > choices.U16(0)) return false;
                current.Id = choices.U16(2 * alternate);
                return true;
            }
            case 2:
            {
                var sequence = sub.Offset(6 + 2 * coverage);
                if (sequence.Length < 2) return false;
                int count = sequence.U16(0);
                // Fonts such as Noto Sans Javanese use an empty replacement to erase a glyph.
                if (count == 0)
                {
                    glyphs.RemoveAt(i);
                    consumed = 0;
                    return true;
                }
                if (count > maxGlyphs - glyphs.Count + 1) throw new InvalidDataException("Overlong glyph sequence.");
                current.Id = sequence.U16(2);
                if (count > 1)
                {
                    current.ExpansionSource = new object();
                    current.ExpansionIndex = 0;
                }
                consumed = count;
                for (int j = 1; j < count; j++)
                    glyphs.Insert(i + j, new(sequence.U16(2 + 2 * j), current.Scalar, current.Start, current.End)
                    {
                        ShapingForm = current.ShapingForm, UnicodeMirrored = current.UnicodeMirrored, LigatureOwner = current.LigatureOwner,
                        LigatureComponent = current.LigatureComponent, Syllable = current.Syllable, KhmerForm = current.KhmerForm,
                        SinhalaForm = current.SinhalaForm, RephCandidate = current.RephCandidate,
                        ExpansionSource = current.ExpansionSource, ExpansionIndex = j,
                        IndicPosition = current.IndicPosition, IndicForm = current.IndicForm,
                        KannadaPosition = current.KannadaPosition, KannadaForm = current.KannadaForm,
                        TeluguPosition = current.TeluguPosition, TeluguForm = current.TeluguForm,
                        IndicSyllableMask = current.IndicSyllableMask,
                        IndicSyllablePosition = current.IndicSyllablePosition, IndicSyllableInputId = current.IndicSyllableInputId
                    });
                return true;
            }
            case 4:
            {
                var set = sub.Offset(6 + 2 * coverage);
                for (int k = 0; k < set.U16(0); k++)
                {
                    var lig = set.Offset(2 + k * 2);
                    int count = lig.U16(2), next = i, matched = 1;
                    HashSet<ShapedGlyph> skipped = null;
                    for (; matched < count; matched++)
                    {
                        int expected = lig.U16(2 + 2 * matched);
                        next = HasOptionalInput ? StepInput(lookup, next, index => glyphs[index].Id == expected, ref skipped)
                            : Step(lookup, next, 1);
                        if (next >= glyphs.Count || !InputEnabled(next) || glyphs[next].Id != expected ||
                            !CanLigateInput(lookup, current, i, glyphs[next])) break;
                    }
                    if (matched != count)
                    {
                        RecordPendingContext(next, current);
                        continue;
                    }
                    // Keep the logical component of intervening marks, even if several
                    // input glyphs share the same source grapheme or are already ligatures.
                    int componentCount = current.ComponentCount;
                    var component = current;
                    int componentStart = 0;
                    for (int index = i + 1; index <= next;)
                    {
                        var part = glyphs[index];
                        if (Ignored(lookup, index, includeTransparentCgj: true) || skipped?.Contains(part) == true)
                        {
                            if (classes.Class(part.Id) == 3)
                            {
                                part.LigatureComponent = part.LigatureOwner == component
                                    ? componentStart + part.LigatureComponent : componentCount - 1;
                                part.LigatureOwner = current;
                            }
                            index++;
                            continue;
                        }
                        component = part;
                        componentStart = componentCount;
                        componentCount += part.ComponentCount;
                        current.Start = Math.Min(current.Start, part.Start);
                        current.End = Math.Max(current.End, part.End);
                        current.PendingContextStart = Math.Min(current.PendingContextStart, part.PendingContextStart);
                        glyphs.RemoveAt(index);
                        next--;
                    }
                    for (int index = next + 1; index < glyphs.Count && glyphs[index].LigatureOwner == component && component != current; index++)
                    {
                        glyphs[index].LigatureOwner = current;
                        glyphs[index].LigatureComponent += componentStart;
                    }
                    current.Id = lig.U16(0);
                    current.ComponentCount = componentCount;
                    current.ExpansionSource = null;
                    current.ExpansionIndex = 0;
                    return true;
                }
                return false;
            }
            case 8:
            {
                int at = 4;
                if (!MatchCoverage(sub, ref at, lookup, i, -1) || !MatchCoverage(sub, ref at, lookup, i, 1)) return false;
                current.Id = sub.U16(at + 2 + 2 * coverage);
                return true;
            }
            default: return false;
        }
    }

    private bool MatchCoverage(FontTable sub, ref int at, FontTable lookup, int cursor, int direction)
    {
        var origin = glyphs[cursor];
        int count = sub.U16(at);
        at += 2;
        for (int k = 0; k < count; k++, at += 2)
        {
            var coverage = sub.Offset(at);
            cursor = ContextualJoinerGlyph.HasValue ? StepContext(lookup, cursor, direction, i => coverage.Coverage(glyphs[i].Id) >= 0) : Step(lookup, cursor, direction);
            if ((uint)cursor >= glyphs.Count || coverage.Coverage(glyphs[cursor].Id) < 0)
            {
                RecordPendingContext(cursor, origin);
                return false;
            }
        }
        return true;
    }

    private bool Context(FontTable lookup, FontTable sub, int start, bool chained, int depth, out int consumed)
    {
        consumed = 1;
        int format = sub.U16(0);
        if (format is < 1 or > 3) return false;
        FontTable inputClass = default, backClass = default, lookClass = default;
        FontTable set = default;
        if (format < 3)
        {
            int index = sub.Offset(2).Coverage(glyphs[start].Id);
            if (index < 0) return false;
            int header = 4;
            if (format == 2)
            {
                if (chained) { backClass = sub.Offset(header); header += 2; }
                inputClass = sub.Offset(header); header += 2;
                if (chained) { lookClass = sub.Offset(header); header += 2; }
                index = inputClass.Class(glyphs[start].Id);
            }
            if (index >= sub.U16(header)) return false;
            set = sub.Offset(header + 2 + 2 * index);
            if (set.Empty) return false;
        }
        int ruleCount = format == 3 ? 1 : set.U16(0);
        for (int r = 0; r < ruleCount; r++)
        {
            FontTable rule = format == 3 ? sub : set.Offset(2 + 2 * r);
            int at = format == 3 ? 2 : 0;
            bool Match(int index, FontTable classDef, int word)
            {
                if ((uint)index >= glyphs.Count) return false;
                int glyph = glyphs[index].Id;
                return format switch { 1 => glyph == word, 2 => classDef.Class(glyph) == word, _ => rule.Slice(word).Coverage(glyph) >= 0 };
            }
            bool ContextMatches(int cursor, int direction, FontTable classDef)
            {
                int n = rule.U16(at); at += 2;
                for (int j = 0; j < n; j++, at += 2)
                {
                    int word = rule.U16(at);
                    cursor = ContextualJoinerGlyph.HasValue ? StepContext(lookup, cursor, direction, i => Match(i, classDef, word)) : Step(lookup, cursor, direction);
                    if (!Match(cursor, classDef, word))
                    {
                        RecordPendingContext(cursor, glyphs[start]);
                        return false;
                    }
                }
                return true;
            }
            if (chained && !ContextMatches(start, -1, backClass)) continue;
            int count = rule.U16(at); at += 2;
            if (count == 0) continue;
            int actions = 0;
            if (!chained) { actions = rule.U16(at); at += 2; }
            int matched = 1, cursor = start;
            if (format == 3) { if (!Match(cursor, default, rule.U16(at))) continue; at += 2; }
            HashSet<ShapedGlyph> skipped = null;
            while (matched < count)
            {
                int expected = rule.U16(at);
                cursor = HasOptionalInput ? StepInput(lookup, cursor, index => Match(index, inputClass, expected), ref skipped)
                    : Step(lookup, cursor, 1);
                if (!Match(cursor, inputClass, expected) || !InputEnabled(cursor)) break;
                at += 2;
                matched++;
            }
            if (matched != count)
            {
                RecordPendingContext(cursor, glyphs[start]);
                continue;
            }
            if (chained && !ContextMatches(cursor, 1, lookClass)) continue;
            if (chained) { actions = rule.U16(at); at += 2; }
            int oldSize = glyphs.Count;
            for (int a = 0; a < actions; a++, at += 4)
            {
                int seq = rule.U16(at);
                // Sequence indices address the input as modified by earlier nested lookups.
                int end = Math.Min(glyphs.Count, cursor + 1 + glyphs.Count - oldSize);
                int index = start;
                for (int step = 0; step < seq && index < end; step++)
                {
                    do { index = Step(lookup, index, 1, includeTransparentCgj: true); }
                    while (index < end && skipped?.Contains(glyphs[index]) == true);
                }
                if (index < end) ApplyAt(Lookup(rule.U16(at + 2)), index, depth + 1, out _);
            }
            consumed = Math.Max(0, cursor - start + 1 + glyphs.Count - oldSize);
            return true;
        }
        return false;
    }
}
