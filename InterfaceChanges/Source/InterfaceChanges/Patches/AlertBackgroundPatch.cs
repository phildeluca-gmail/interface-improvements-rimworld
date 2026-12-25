using System;
using HarmonyLib;
using InterfaceChanges.Core;
using RimWorld;
using UnityEngine;
using Verse;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Patches
{
    // Prefix on RimWorld.Alert.DrawAt: the grey of the resource strip box
    // behind an alert line that has no colour of its own (ii-architecture.md
    // section 31, Q71.3, Q71.6-A). A prefix, so the text draws on top.
    [HarmonyPatch(typeof(Alert), nameof(Alert.DrawAt))]
    public static class AlertBackgroundPatch
    {
        // Alert.BGColor is protected virtual; the delegate calls the override.
        private static readonly Func<Alert, Color> bgColor =
            AccessTools.MethodDelegate<Func<Alert, Color>>(AccessTools.PropertyGetter(typeof(Alert), "BGColor"));
        private static bool logged;

        public static void Prefix(Alert __instance, float topY)
        {
            if (!InterfaceChangesMod.Settings.drawTextBackgrounds || Event.current.type != EventType.Repaint
                || bgColor(__instance).a > 0f)
            {
                return;
            }

            // The rect Alert.DrawAt itself uses.
            Widgets.DrawRectFast(new Rect(UI.screenWidth - Alert.Width, topY, Alert.Width, __instance.Height), ResourceReadoutShiftPatch.BoxColor);
            if (!logged)
            {
                logged = true;
                Logger.Info("BACKGROUND applied: alerts");
            }
        }
    }
}
