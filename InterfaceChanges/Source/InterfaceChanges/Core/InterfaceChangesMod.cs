using System;
using HarmonyLib;
using InterfaceChanges.Patches;
using Logger = InterfaceChanges.Utility.Logger;
using UnityEngine;
using Verse;

namespace InterfaceChanges.Core
{
    // Entry point. RimWorld builds one of these per load and hands it the
    // ModContentPack. See ic-architecture.md.
    public class InterfaceChangesMod : Mod
    {
        public static InterfaceChangesSettings Settings;

        public InterfaceChangesMod(ModContentPack content) : base(content)
        {
            Settings = GetSettings<InterfaceChangesSettings>();
            Harmony harmony = new Harmony("phildeluca.interfacechanges");
            // The classes carrying [HarmonyPatch], one at a time: this is what
            // harmony.PatchAll() does, but one that fails does not stop the rest.
            foreach (Type type in AccessTools.GetTypesFromAssembly(typeof(InterfaceChangesMod).Assembly))
            {
                Safely(type.Name, () => harmony.CreateClassProcessor(type).Patch());
            }
            Safely(nameof(SelectionNamesPatch), () => SelectionNamesPatch.Apply(harmony));
            Safely(nameof(BoardingStatusPatch), () => BoardingStatusPatch.Apply(harmony));
            Safely(nameof(SurgeryUnassignedPartsPatch), () => SurgeryUnassignedPartsPatch.Apply(harmony));
            Safely(nameof(MinSurgerySkillPatch), () => MinSurgerySkillPatch.Apply(harmony));
            Safely(nameof(SolarFlareCountdownPatch), () => SolarFlareCountdownPatch.Apply(harmony));
            Safely(nameof(WorkerListPatches), () => WorkerListPatches.Apply(harmony));
            Safely(nameof(TabLabelPatch), () => TabLabelPatch.Apply(harmony));
            Safely(nameof(NeedsSocialPatch), () => NeedsSocialPatch.Apply(harmony));
            Safely(nameof(AssignScrollPatch), () => AssignScrollPatch.Apply(harmony));
            Safely(nameof(ColonistBarPatches), () => ColonistBarPatches.Apply(harmony));
            Safely(nameof(ColonistBarCollapsePatch), () => ColonistBarCollapsePatch.Apply(harmony));
            Safely(nameof(TradeDividerPatches), () => TradeDividerPatches.Apply(harmony));
            Safely(nameof(ResourceReadoutShiftPatch), () => ResourceReadoutShiftPatch.Apply(harmony));
            Safely(nameof(PlaySettingsIconsPatch), () => PlaySettingsIconsPatch.Apply(harmony));
            Safely(nameof(HealthBoxesPatch), () => HealthBoxesPatch.Apply(harmony));
            Safely(nameof(SaveAndExitButtonPatch), () => SaveAndExitButtonPatch.Apply(harmony));
            Safely(nameof(TraderLetterPatch), () => TraderLetterPatch.Apply(harmony));
            Safely(nameof(TabCyclePatch), () => TabCyclePatch.Apply(harmony));
            Safely(nameof(BillNamePatches), () => BillNamePatches.Apply(harmony));
            Safely("MessageFilter", () => InterfaceChanges.MessageKinds.MessageFilter.Apply(harmony));
            Safely("DropButtonCompat", Utility.DropButtonCompat.Evaluate);
            Logger.Info("Loaded.");
        }

        // One patch that throws must not cost the player the whole mod: an
        // exception out of this constructor leaves RimWorld without the mod.
        private static void Safely(string name, Action apply)
        {
            try
            {
                apply();
            }
            catch (Exception ex)
            {
                Logger.Warning(name + " failed to apply, that feature is off this session; the others carry on. " + ex);
            }
        }

        // Writes ModSettings to disk now; called when a standard bill set
        // is saved, renamed or deleted so it survives a crash.
        public static void SaveSettings()
        {
            LoadedModManager.GetMod<InterfaceChangesMod>().WriteSettings();
        }

        // RimWorld calls this when the settings window closes; a changed
        // minimum surgery skill takes effect here, not while the slider moves.
        public override void WriteSettings()
        {
            base.WriteSettings();
            MinSurgerySkillPatch.NotifySettingsClosed();
        }

        public override void DoSettingsWindowContents(Rect inRect)
        {
            Settings.DoWindowContents(inRect);
        }

        // Must match About.xml's <name> exactly - the Mod options list is
        // drawn from this string, not from About.xml.
        public override string SettingsCategory()
        {
            return "Ketjak's Interface Improvements";
        }
    }
}
