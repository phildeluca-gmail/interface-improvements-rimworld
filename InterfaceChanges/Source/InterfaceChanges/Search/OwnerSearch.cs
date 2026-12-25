using RimWorld;
using Verse;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Search
{
    // Filter box of the owner assignment window (beds and other owned
    // buildings), ii-architecture.md section 29. Patches are in
    // Patches/OwnerSearchPatches.
    public static class OwnerSearch
    {
        public static readonly QuickSearchWidget Widget = new QuickSearchWidget();

        // The window the box was last drawn in; another one means it was just opened.
        public static Dialog_AssignBuildingOwner Current;
        public static bool FocusPending;

        private static string lastQuery;
        private static int shown;
        private static int total;

        // Match on the name only (Q69.2). Animals may have no Name.
        public static bool Matches(Pawn p)
        {
            return Widget.filter.Matches(p.LabelShort) || (p.Name != null && Widget.filter.Matches(p.Name.ToStringFull));
        }

        public static void Open(Dialog_AssignBuildingOwner window)
        {
            // A closed window is only noticed here, at the next opening.
            if (lastQuery != null)
            {
                Logger.Info("OWNER FILTER end: window replaced, last query \"" + lastQuery + "\", " + shown + " of " + total + " candidates shown");
                lastQuery = null;
            }
            Widget.Reset();
            Current = window;
            FocusPending = true;
        }

        public static void Note(string building, int kept, int candidates)
        {
            if (lastQuery == null) Logger.Info("OWNER FILTER start: on " + building);
            lastQuery = Widget.filter.Text;
            shown = kept;
            total = candidates;
        }
    }
}
