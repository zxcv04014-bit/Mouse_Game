using UnityEngine;

// Keep IMGUI titles and Canvas text on the same typeface and Korean fallback chain.
public static class MouseUiFont
{
    private static Font shared;

    public static Font Shared
    {
        get
        {
            if (shared) return shared;
            var original = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var names = new System.Collections.Generic.List<string>(original.fontNames);
            names.AddRange(new[] { "Malgun Gothic", "Apple SD Gothic Neo", "Noto Sans CJK KR", "Arial" });
            shared = Font.CreateDynamicFontFromOSFont(names.ToArray(), 24);
            return shared ? shared : original;
        }
    }
}
