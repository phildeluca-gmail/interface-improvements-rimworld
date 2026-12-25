using System.Collections.Generic;
using InterfaceChanges.Bills;
using UnityEngine;
using RimWorld;
using Verse;

namespace InterfaceChanges.Core
{
    public class InterfaceChangesSettings : ModSettings
    {
        // Default ON, ordered 2026-10-05: "The default setting for both is
        // KEEP equipped weapons."
        public bool keepEquippedWeapons = true;

        // Larger colonist bar group, ic-architecture.md section 9. Default on:
        // the ask was for it to happen, not to be found and switched on.
        public bool enlargeCurrentMapGroup = true;
        public float mapGroupSizePercent = 150f;
        // Ordered 2026-10-10: the enlarged group may wrap across up to this many rows.
        public int mapGroupMaxRows = 5;

        // Standard bill sets, ii-architecture.md section 13. Global, so they
        // outlive any save, like Standard Cargo's templates.
        public List<BillSet> billSets = new List<BillSet>();

        // On-screen message kinds, ii-architecture.md section 17.
        // Master switch for the message list, ii-architecture.md section 17 (13.1, 2026-11-07).
        public bool filterMessages = true;
        public List<InterfaceChanges.MessageKinds.MessageKindEntry> messageKinds = new List<InterfaceChanges.MessageKinds.MessageKindEntry>();

        // ii-architecture.md section 26. Persisted state of the Show table radius button.
        public bool showTableRadius = false;
        public bool showRoofSupport = false;

        // ii-architecture.md section 41.
        public bool forbiddenStructuresAlertEnabled = true;

        // ii-architecture.md section 44, Q181.8-A: default on.
        public bool showUnassignedParts = true;

        // ii-architecture.md section 28.5, Q68.5: default on.
        public bool assignOwnerFromMenu = true;

        // ii-architecture.md section 49, Q203.4-C/E: default on, also an icon in the play-settings row.
        public bool showHealthBoxes = true;

        // ii-architecture.md section 54: default on.
        public bool solarFlareCountdown = true;

        // ii-architecture.md section 55 (Q215.1-A): other maps and caravans shrink to one labelled box. Default on.
        public bool collapseOtherBarGroups = true;

        // ii-architecture.md section 30, Q70.4: default on.
        public bool prisonersAlertEnabled = true;

        // ii-architecture.md section 31, Q71.5: default on.
        public bool drawTextBackgrounds = true;

        // ii-architecture.md section 29, Q69.3: own setting, default on.
        public bool ownerSearchEnabled = true;

        // ii-architecture.md section 32, Q72.4: own setting, default on.
        public bool pawnNoteEnabled = true;

        // ii-architecture.md section 47. Colony-wide, 0 = no limit.
        public int minSurgerySkill = 0;
        private string minSurgeryBuffer;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref keepEquippedWeapons, "keepEquippedWeapons", true);
            Scribe_Values.Look(ref enlargeCurrentMapGroup, "enlargeCurrentMapGroup", true);
            Scribe_Values.Look(ref mapGroupSizePercent, "mapGroupSizePercent", 150f);
            Scribe_Values.Look(ref mapGroupMaxRows, "mapGroupMaxRows", 5);
            Scribe_Collections.Look(ref billSets, "billSets", LookMode.Deep);
            if (billSets == null) billSets = new List<BillSet>();
            Scribe_Values.Look(ref showTableRadius, "showTableRadius", false);
            Scribe_Values.Look(ref showRoofSupport, "showRoofSupport", false);
            Scribe_Values.Look(ref forbiddenStructuresAlertEnabled, "forbiddenStructuresAlertEnabled", true);
            Scribe_Values.Look(ref showUnassignedParts, "showUnassignedParts", true);
            Scribe_Values.Look(ref assignOwnerFromMenu, "assignOwnerFromMenu", true);
            Scribe_Values.Look(ref showHealthBoxes, "showHealthBoxes", true);
            Scribe_Values.Look(ref solarFlareCountdown, "solarFlareCountdown", true);
            Scribe_Values.Look(ref collapseOtherBarGroups, "collapseOtherBarGroups", true);
            Scribe_Values.Look(ref prisonersAlertEnabled, "prisonersAlertEnabled", true);
            Scribe_Values.Look(ref drawTextBackgrounds, "drawTextBackgrounds", true);
            Scribe_Values.Look(ref ownerSearchEnabled, "ownerSearchEnabled", true);
            Scribe_Values.Look(ref pawnNoteEnabled, "pawnNoteEnabled", true);
            Scribe_Values.Look(ref minSurgerySkill, "minSurgerySkill", 0);
            minSurgerySkill = Mathf.Clamp(minSurgerySkill, 0, 20);
            Scribe_Values.Look(ref filterMessages, "filterMessages", true);
            Scribe_Collections.Look(ref messageKinds, "messageKinds", LookMode.Deep);
            if (messageKinds == null) messageKinds = new List<InterfaceChanges.MessageKinds.MessageKindEntry>();
        }

        // Label, slider and number entry kept in step. The change is applied
        // (and running surgery interrupted) when the window closes.
        private void DoMinSurgerySkillRow(Listing_Standard listing)
        {
            Rect row = listing.GetRect(30f);
            Rect labelRect = row.LeftPart(0.45f);
            Rect entryRect = row.RightPart(0.12f);
            Rect sliderRect = new Rect(labelRect.xMax + 8f, row.y, row.width - labelRect.width - entryRect.width - 16f, row.height);
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(labelRect, "Minimum surgery skill");
            Text.Anchor = TextAnchor.UpperLeft;
            TooltipHandler.TipRegion(row, "The lowest Medicine skill a doctor needs to start a surgery bill, on any patient, animals included, whether by itself or by your order. 0 means no limit. Giving drugs, euthanizing, anesthetizing and tending wounds are not limited. Raising the number and closing this window stops doctors below it who are mid-surgery.");
            int before = minSurgerySkill;
            int fromSlider = Mathf.Clamp(Mathf.RoundToInt(Widgets.HorizontalSlider(sliderRect, before, 0f, 20f, true)), 0, 20);
            if (fromSlider != before)
            {
                minSurgerySkill = fromSlider;
                minSurgeryBuffer = fromSlider.ToString();
            }
            // TextFieldNumeric turns an empty or unreadable box into 0 once it loses
            // focus or the window is reopened; show the current number instead.
            // The control name is the one TextFieldNumeric gives its box.
            string boxName = "TextField" + entryRect.y.ToString("F0") + entryRect.x.ToString("F0");
            if (GUI.GetNameOfFocusedControl() != boxName && !int.TryParse(minSurgeryBuffer, out _))
            {
                minSurgeryBuffer = null;
            }
            Widgets.TextFieldNumeric(entryRect, ref minSurgerySkill, ref minSurgeryBuffer, 0f, 20f);
            minSurgerySkill = Mathf.Clamp(minSurgerySkill, 0, 20);
        }

        public void DoWindowContents(Rect inRect)
        {
            var listing = new Listing_Standard();
            listing.Begin(inRect);
            listing.CheckboxLabeled("Drop everything keeps equipped weapons", ref keepEquippedWeapons,
                "On (default): the weapon a pawn is holding stays in their hands; everything else is dropped. Weapons carried in the inventory are still dropped. Off: the equipped weapon is dropped too.");
            listing.CheckboxLabeled("Forbidden blueprints alert", ref forbiddenStructuresAlertEnabled,
                "Adds an alert counting forbidden blueprints and frames (half-built) of your faction on every home map. Click it to jump through them.");
            listing.CheckboxLabeled("Prisoners here alert", ref prisonersAlertEnabled,
                "Adds an alert counting the prisoners on the map you are looking at. Click it to go through them.");
            listing.CheckboxLabeled("Grey background behind the resource list and alerts", ref drawTextBackgrounds,
                "Draws the colonist bar's grey behind the resource list at the left and behind the alert lines on the right that have no colour of their own.");
            listing.CheckboxLabeled("Filter box in the bed owner window", ref ownerSearchEnabled,
                "Adds a box that narrows the pawns offered as owners by name. Owners stay listed.");
            listing.CheckboxLabeled("Pawn note in the lower-left box", ref pawnNoteEnabled,
                "With one pawn selected, the last line of the box holds a note of up to 30 characters. Click it to write; Enter saves, Escape cancels.");
            listing.CheckboxLabeled("Show replacement part counts in the operation menu", ref showUnassignedParts,
                "Adds \"(N)\" to install-bionic/prosthetic/implant operations: matching items on the map minus operations already queued for that recipe. Peg legs, wooden hands and wooden feet show none.");
            listing.CheckboxLabeled("Right-click a bed to assign the selected pawn as owner", ref assignOwnerFromMenu,
                "With one pawn selected, right-clicking a bed with a free sleeping slot offers to make that pawn an owner. Greyed with the reason when the pawn cannot own it.");
            bool boxesBefore = showHealthBoxes;
            listing.CheckboxLabeled("Colonist bar health boxes", ref showHealthBoxes,
                "Red box on a colonist bar entry: a missing part or organ (not fingers, toes or noses). Yellow box: a replacement part as simple as a prosthetic or simpler (peg leg, wooden hand, denture, simple prosthetics). Red wins over yellow. Same switch as the icon at the bottom right.");
            if (boxesBefore != showHealthBoxes) InterfaceChanges.Health.HealthBoxes.NoteCheckboxChanged(showHealthBoxes);
            listing.CheckboxLabeled("Time left on the solar flare notice", ref solarFlareCountdown,
                "Adds the time left to the solar flare line on the right of the screen. Permanent flares show none.");
            bool collapseBefore = collapseOtherBarGroups;
            listing.CheckboxLabeled("Colonist bar: only the map on screen shows its people", ref collapseOtherBarGroups,
                "On (default): the bar draws only the people of the map you are looking at. Every other map and caravan becomes one small box labelled with its short name (three letters and two digits, like Cit01); click it to go there. Makes the game run faster with many colonists. Off: the normal bar. Note: the next and previous colonist keys then step through the people of the map on screen only.");
            if (collapseBefore != collapseOtherBarGroups) InterfaceChanges.Patches.ColonistBarCollapsePatch.NoteCheckboxChanged(collapseOtherBarGroups);
            DoMinSurgerySkillRow(listing);
            listing.GapLine();
            bool wasOn = enlargeCurrentMapGroup;
            float wasPercent = mapGroupSizePercent;
            int wasRows = mapGroupMaxRows;
            listing.CheckboxLabeled("Enlarge the colonist bar group of the map on screen", ref enlargeCurrentMapGroup,
                "The group of colonists for the map you are looking at grows; the other groups slide outward and shrink only if they would run off the screen. Needs two or more groups (another map or a caravan).");
            if (enlargeCurrentMapGroup)
            {
                listing.Label("Size: " + mapGroupSizePercent.ToString("F0") + "% of vanilla's size");
                mapGroupSizePercent = Mathf.Round(listing.Slider(mapGroupSizePercent, 100f, 300f));
                listing.Label("Most rows the enlarged group may use: " + mapGroupMaxRows);
                mapGroupMaxRows = Mathf.Clamp(Mathf.RoundToInt(listing.Slider(mapGroupMaxRows, 1f, 5f)), 1, 5);
            }
            float used = listing.CurHeight;
            listing.End();
            InterfaceChanges.MessageKinds.MessageFilter.DoSettingsList(new Rect(inRect.x, inRect.y + used + 8f, inRect.width, inRect.height - used - 8f));
            if ((wasOn != enlargeCurrentMapGroup || wasPercent != mapGroupSizePercent || wasRows != mapGroupMaxRows)
                && Current.ProgramState == ProgramState.Playing)
            {
                Find.ColonistBar?.MarkColonistsDirty();
            }
        }
    }
}
