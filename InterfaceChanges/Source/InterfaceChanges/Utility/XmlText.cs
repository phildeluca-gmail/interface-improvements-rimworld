using System.Text;

namespace InterfaceChanges.Utility
{
    // Text the player typed or pasted, made safe to save.
    public static class XmlText
    {
        // The save's XML writer throws on some characters and the whole save is
        // lost: a pasted vertical tab, or half an emoji cut at a length limit.
        // Control characters, unpaired surrogates and U+FFFE/U+FFFF are dropped.
        public static string Clean(string text)
        {
            if (text == null)
            {
                return "";
            }

            var kept = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    kept.Append(c).Append(text[++i]);
                }
                else if (!char.IsControl(c) && !char.IsSurrogate(c) && c != '\uFFFE' && c != '\uFFFF')
                {
                    kept.Append(c);
                }
            }

            return kept.ToString();
        }
    }
}
