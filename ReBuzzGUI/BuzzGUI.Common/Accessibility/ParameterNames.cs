using BuzzGUI.Interfaces;

namespace BuzzGUI.Common.Accessibility
{
    /// <summary>
    /// Parameter names as screen readers say them. Some machines name sub-parameters " - Decay", meaning "under
    /// the parameter above" (FSM Infector); those are spoken with that parameter's name: "Amp Env, Decay".
    /// </summary>
    public static class ParameterNames
    {
        static bool IsSubName(string name) => name != null && name.TrimStart().StartsWith("-") && name.Trim().Length > 1;

        static string Clean(string name) => (name ?? "").Trim().TrimStart('-').Trim();

        public static string Spoken(IParameter p, int track)
        {
            if (p == null) return "";
            string raw = p.GetDisplayName(track);
            if (string.IsNullOrWhiteSpace(raw)) raw = p.Name ?? "";
            if (!IsSubName(raw)) return raw.Trim();

            var all = p.Group?.Parameters;
            if (all != null)
            {
                for (int i = p.IndexInGroup - 1; i >= 0 && i < all.Count; i--)
                {
                    string above = all[i].Name;
                    if (!string.IsNullOrWhiteSpace(above) && !IsSubName(above))
                        return above.Trim() + ", " + Clean(raw);
                }
            }
            return Clean(raw);
        }
    }
}
