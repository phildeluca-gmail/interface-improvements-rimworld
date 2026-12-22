using System.Collections.Generic;
using RimWorld;
using Verse;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.PodRebuild
{
    // Automatic transport pod rebuild, ii-architecture.md section 56 (Q220).
    // A GameComponent, so no Harmony patch is needed for the polling or the save data.
    // Every 250 ticks it looks at the pod launchers of each map (ListerThings, indexed by
    // def, so no search of all things). A launcher whose fueling port cell holds no pod,
    // pod blueprint or pod frame gets a pod blueprint, placed the way the vanilla
    // "Build transport pod" button places it. Saved: only the ids of launchers switched OFF,
    // so every launcher, new or already in a save, starts ON.
    public class PodRebuildComponent : GameComponent
    {
        private const int PollInterval = 250;

        private List<int> switchedOff = new List<int>();
        private int ticks;

        // Not saved. launcher id -> last problem and how many polls in a row it was seen.
        private readonly Dictionary<int, string> lastProblem = new Dictionary<int, string>();
        private readonly Dictionary<int, int> problemCount = new Dictionary<int, int>();
        private List<ThingDef> launcherDefs;

        public PodRebuildComponent(Game game)
        {
        }

        public static PodRebuildComponent Instance
        {
            get { return Current.Game != null ? Current.Game.GetComponent<PodRebuildComponent>() : null; }
        }

        public bool IsOn(Thing launcher)
        {
            return !switchedOff.Contains(launcher.thingIDNumber);
        }

        public void SetOn(Thing launcher, bool on)
        {
            if (on)
            {
                switchedOff.Remove(launcher.thingIDNumber);
            }
            else if (!switchedOff.Contains(launcher.thingIDNumber))
            {
                switchedOff.Add(launcher.thingIDNumber);
            }
            lastProblem.Remove(launcher.thingIDNumber);
            problemCount.Remove(launcher.thingIDNumber);
            Logger.Info("Pod rebuild " + (on ? "switched on" : "switched off") + " for " + launcher.LabelCap + " at " + launcher.Position + ".");
        }

        public string LastProblem(Thing launcher)
        {
            string text;
            return lastProblem.TryGetValue(launcher.thingIDNumber, out text) ? text : null;
        }

        public override void ExposeData()
        {
            Scribe_Collections.Look(ref switchedOff, "podRebuildSwitchedOff", LookMode.Value);
            if (switchedOff == null)
            {
                switchedOff = new List<int>();
            }
        }

        public override void GameComponentTick()
        {
            ticks++;
            if (ticks % PollInterval != 0)
            {
                return;
            }
            Poll();
        }

        private void Poll()
        {
            if (launcherDefs == null)
            {
                launcherDefs = new List<ThingDef>();
                foreach (ThingDef def in DefDatabase<ThingDef>.AllDefs)
                {
                    if (typeof(Building_PodLauncher).IsAssignableFrom(def.thingClass))
                    {
                        launcherDefs.Add(def);
                    }
                }
            }
            ThingDef pod = ThingDefOf.TransportPod;
            List<Map> maps = Find.Maps;
            for (int m = 0; m < maps.Count; m++)
            {
                Map map = maps[m];
                for (int d = 0; d < launcherDefs.Count; d++)
                {
                    List<Thing> things = map.listerThings.ThingsOfDef(launcherDefs[d]);
                    for (int i = 0; i < things.Count; i++)
                    {
                        Building launcher = things[i] as Building;
                        if (launcher != null && launcher.Faction == Faction.OfPlayer && IsOn(launcher)
                            && map.designationManager.DesignationOn(launcher, DesignationDefOf.Deconstruct) == null)
                        {
                            Check(launcher, map, pod);
                        }
                    }
                }
            }
        }

        private void Check(Building launcher, Map map, ThingDef pod)
        {
            int id = launcher.thingIDNumber;
            IntVec3 cell = FuelingPortUtility.GetFuelingPortCell(launcher);
            if (!cell.InBounds(map))
            {
                return;
            }
            if (Covered(cell, map, pod))
            {
                lastProblem.Remove(id);
                problemCount.Remove(id);
                return;
            }
            string problem = null;
            if (BuildCopyCommandUtility.FindAllowedDesignator(pod) == null)
            {
                problem = "the transport pod cannot be built yet (research missing or hidden)";
            }
            else
            {
                AcceptanceReport report = GenConstruct.CanPlaceBlueprintAt(pod, cell, pod.defaultPlacingRot, map);
                if (!report.Accepted)
                {
                    problem = report.Reason;
                }
            }
            if (problem == null)
            {
                GenConstruct.PlaceBlueprintForBuild(pod, cell, map, pod.defaultPlacingRot, Faction.OfPlayer, null);
                lastProblem.Remove(id);
                problemCount.Remove(id);
                Logger.Info("Pod rebuild: transport pod blueprint queued at " + cell + " for " + launcher.LabelCap + " on " + map + ".");
                return;
            }
            // A pod leaving by launch can block its cell for a moment, so a problem is
            // logged only when seen at two polls in a row, and once per distinct reason.
            string previous;
            int count;
            problemCount.TryGetValue(id, out count);
            lastProblem.TryGetValue(id, out previous);
            count = previous == problem ? count + 1 : 1;
            problemCount[id] = count;
            lastProblem[id] = problem;
            if (count == 2)
            {
                Logger.Info("Pod rebuild: could not queue a transport pod at " + cell + " for " + launcher.LabelCap + " on " + map + ": " + problem + ".");
            }
        }

        // The cell already holds a pod, or a blueprint or frame that will become one.
        private static bool Covered(IntVec3 cell, Map map, ThingDef pod)
        {
            List<Thing> list = cell.GetThingList(map);
            for (int i = 0; i < list.Count; i++)
            {
                ThingDef def = list[i].def;
                if (def == pod || def.entityDefToBuild == pod)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
