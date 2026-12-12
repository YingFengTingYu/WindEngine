namespace WindEngine.Fonts.Sources
{
    internal readonly record struct FontSource(FontFace Face, float Scale);

    // Resolve once per font, even when several layers refer to the same asset.
    internal sealed class FontSourceResolver(Func<string, FontFace> readFace)
    {
        private readonly Dictionary<string, FontFace> loaded = new(StringComparer.Ordinal);

        internal FontSource[] Resolve(ResolvedFontLayer style)
        {
            int count = style.Sources?.Length ?? style.Fallback.Length + 1;
            List<FontSource> result = new(count);
            for (int i = 0; i < count; i++)
            {
                var source = style.Sources?[i];
                string id = source?.Resource ?? (i == 0 ? style.Font : style.Fallback[i - 1]);
                string key = id ?? string.Empty;
                if (!loaded.TryGetValue(key, out var face)) loaded.Add(key, face = readFace(id));
                if (face == null) continue;
                float scale = source?.Scale ?? 1f;
                if (source?.NormalizeHeight == true)
                {
                    float primary = result.Count == 0 ? face.EmHeight : result[0].Face.EmHeight;
                    if (face.EmHeight <= 0 || primary <= 0)
                        throw new InvalidDataException("normalize_height requires positive font vertical metrics: " + id);
                    scale *= primary / face.EmHeight;
                }
                result.Add(new(face, scale));
            }
            return result.ToArray();
        }
    }
}
