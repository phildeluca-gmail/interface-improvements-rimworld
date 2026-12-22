using System.Collections.Generic;
using HarmonyLib;
using InterfaceChanges.PodRebuild;
using RimWorld;
using UnityEngine;
using Verse;

namespace InterfaceChanges.Patches
{
    // Postfix on RimWorld.Building_PodLauncher.GetGizmos: adds the "Rebuild pod" toggle
    // (ii-architecture.md section 56, Q220). The class declares that method itself.
    // The state and the rebuilding live in PodRebuildComponent.
    [HarmonyPatch(typeof(Building_PodLauncher), nameof(Building_PodLauncher.GetGizmos))]
    public static class PodRebuildGizmoPatch
    {
        public static IEnumerable<Gizmo> Postfix(IEnumerable<Gizmo> gizmos, Building_PodLauncher __instance)
        {
            foreach (Gizmo gizmo in gizmos)
            {
                yield return gizmo;
            }
            if (__instance == null || __instance.Faction != Faction.OfPlayer || __instance.Map == null)
            {
                yield break;
            }
            PodRebuildComponent comp = PodRebuildComponent.Instance;
            if (comp == null)
            {
                yield break;
            }
            yield return Make(__instance, comp);
        }

        private static Gizmo Make(Building_PodLauncher launcher, PodRebuildComponent comp)
        {
            ThingDef pod = ThingDefOf.TransportPod;
            Designator_Build designator = BuildCopyCommandUtility.FindAllowedDesignator(pod);
            string desc = "When on, a transport pod blueprint is placed again at this launcher whenever its pod is gone "
                + "(launched, destroyed or never built), if the game allows it there. Colonists build it as usual.";
            string problem = comp.LastProblem(launcher);
            if (problem != null)
            {
                desc += "\n\nLast problem: " + problem + ".";
            }
            Command_Toggle cmd = new Command_Toggle
            {
                defaultLabel = "Rebuild pod",
                defaultDesc = desc,
                icon = designator != null && designator.icon != null ? designator.icon : pod.uiIcon,
                isActive = () => comp.IsOn(launcher),
                toggleAction = () => comp.SetOn(launcher, !comp.IsOn(launcher))
            };
            if (designator == null)
            {
                cmd.Disable("The transport pod cannot be built yet (research missing).");
            }
            return cmd;
        }
    }
}
