using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using InterfaceChanges.Core;
using RimWorld;
using Verse;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Alerts
{
    // ii-architecture.md section 41. One alert in the right-edge stack: "Forbidden
    // blueprints: N", covering forbidden blueprints and frames (half-built) of the
    // player's faction on every player home map; no built buildings, no doors. Vanilla's Alert.OnClick
    // does the click-through across maps, so no patch is needed; AlertsReadout finds
    // Alert subclasses by reflection.
    public class Alert_ForbiddenStructures : Alert
    {
        private const int ScanInterval = 250;
        private const int MaxNamesLogged = 15;

        private static readonly ThingRequestGroup[] Groups =
        {
            ThingRequestGroup.Blueprint,
            ThingRequestGroup.BuildingFrame,
        };

        private readonly List<Thing> culprits = new List<Thing>();
        private readonly Dictionary<int, Thing> previous = new Dictionary<int, Thing>();
        private int lastScanTick = -ScanInterval - 1;
        private bool wasUp;
        private Game scannedGame;

        public Alert_ForbiddenStructures()
        {
            defaultPriority = AlertPriority.Medium;
        }

        public override string GetLabel()
        {
            return "Forbidden blueprints: " + culprits.Count;
        }

        public override TaggedString GetExplanation()
        {
            var sb = new StringBuilder("Forbidden blueprints and frames (half-built):\n");
            foreach (var mapGroup in culprits.GroupBy(t => t.Map))
            {
                sb.Append("\n").Append(MapLabel(mapGroup.Key)).Append(": ");
                sb.Append(string.Join(", ", mapGroup.GroupBy(t => t.def.label)
                    .Select(g => g.Key + " x" + g.Count()).ToArray()));
            }
            return sb.ToString();
        }

        public override AlertReport GetReport()
        {
            if (Current.ProgramState != ProgramState.Playing || Find.TickManager == null) return AlertReport.Inactive;

            if (!InterfaceChangesMod.Settings.forbiddenStructuresAlertEnabled)
            {
                if (wasUp) End("setting turned off");
                return AlertReport.Inactive;
            }

            int now = Find.TickManager.TicksGame;
            // A different game, or ticks running backwards: a different save was loaded into this instance.
            if (scannedGame != Current.Game || now < lastScanTick || now - lastScanTick >= ScanInterval)
            {
                if (scannedGame != null && scannedGame != Current.Game && wasUp) End("another game loaded");
                scannedGame = Current.Game;
                lastScanTick = now;
                Recompute();
            }
            else
            {
                Prune();
            }
            return culprits.Count > 0 ? AlertReport.CulpritsAre(culprits) : AlertReport.Inactive;
        }

        protected override void OnClick()
        {
            base.OnClick();
            int index = AccessTools.FieldRefAccess<Alert, int>("jumpToTargetCycleIndex")(this);
            var selected = Find.Selector.SingleSelectedObject as Thing;
            bool right = UnityEngine.Event.current != null && UnityEngine.Event.current.button == 1;
            Logger.Info("ALERT Forbidden blueprints clicked (" + (right ? "right" : "left") + "): "
                + culprits.Count + " things, index " + index + ", selected " + (selected != null ? Describe(selected) : "none"));
        }

        // Between scans, and while paused (ticks do not advance), drop things that were
        // destroyed, despawned or allowed, so the alert and the camera jump never hold a
        // dead thing. No allocation unless something left.
        private void Prune()
        {
            bool removed = false;
            for (int i = culprits.Count - 1; i >= 0; i--)
            {
                Thing t = culprits[i];
                // Same test the full scan uses: player faction, on a player home map.
                if ((t is Blueprint || t is Frame) && t.Spawned && !t.Destroyed && t.Faction == Faction.OfPlayer && t.Map != null && t.Map.IsPlayerHome)
                {
                    CompForbiddable comp = t.TryGetComp<CompForbiddable>();
                    if (comp != null && comp.Forbidden) continue;
                }
                culprits.RemoveAt(i);
                removed = true;
            }
            if (removed) LogChange();
        }

        private void Recompute()
        {
            culprits.Clear();
            var seen = new HashSet<int>();
            foreach (Map map in Find.Maps)
            {
                if (!map.IsPlayerHome) continue;
                foreach (ThingRequestGroup group in Groups)
                {
                    List<Thing> list = map.listerThings.ThingsInGroup(group);
                    for (int i = 0; i < list.Count; i++)
                    {
                        Thing t = list[i];
                        if (!(t is Blueprint || t is Frame) || t.Faction != Faction.OfPlayer) continue;
                        // Generated blueprint and frame defs all carry CompForbiddable; null-check kept for modded classes.
                        CompForbiddable comp = t.TryGetComp<CompForbiddable>();
                        if (comp == null || !comp.Forbidden) continue;
                        if (seen.Add(t.thingIDNumber)) culprits.Add(t);
                    }
                }
            }
            culprits.Sort(Compare);
            LogChange();
        }

        private static int Compare(Thing a, Thing b)
        {
            int c = a.Map.uniqueID.CompareTo(b.Map.uniqueID);
            if (c != 0) return c;
            c = a.Position.z.CompareTo(b.Position.z);
            return c != 0 ? c : a.Position.x.CompareTo(b.Position.x);
        }

        private void LogChange()
        {
            var joined = new List<string>();
            var left = new List<string>();
            var current = new Dictionary<int, Thing>();
            foreach (Thing t in culprits)
            {
                current[t.thingIDNumber] = t;
                if (!previous.ContainsKey(t.thingIDNumber)) joined.Add(Describe(t));
            }
            foreach (var kv in previous)
            {
                if (!current.ContainsKey(kv.Key)) left.Add(Describe(kv.Value) + " (" + WhyLeft(kv.Value) + ")");
            }

            if (joined.Count > 0 || left.Count > 0)
            {
                if (!wasUp && culprits.Count > 0)
                    Logger.Info("ALERT Forbidden blueprints start: " + culprits.Count + ", joined " + Names(joined));
                else if (culprits.Count == 0)
                    Logger.Info("ALERT Forbidden blueprints end: " + previous.Count + " -> 0, left " + Names(left));
                else
                    Logger.Info("ALERT Forbidden blueprints changed: " + previous.Count + " -> " + culprits.Count
                        + (joined.Count > 0 ? ", joined " + Names(joined) : "") + (left.Count > 0 ? ", left " + Names(left) : ""));
            }

            wasUp = culprits.Count > 0;
            previous.Clear();
            foreach (var kv in current) previous[kv.Key] = kv.Value;
        }

        private void End(string why)
        {
            Logger.Info("ALERT Forbidden blueprints end: " + why);
            culprits.Clear();
            previous.Clear();
            wasUp = false;
        }

        private static string WhyLeft(Thing t)
        {
            if (t.Destroyed) return "destroyed or built over";
            if (!t.Spawned) return "despawned";
            CompForbiddable comp = t.TryGetComp<CompForbiddable>();
            if (comp != null && !comp.Forbidden) return "allowed";
            return "no longer a home map or player faction";
        }

        private static string Names(List<string> names)
        {
            if (names.Count <= MaxNamesLogged) return string.Join("; ", names.ToArray());
            return string.Join("; ", names.Take(MaxNamesLogged).ToArray()) + "; +" + (names.Count - MaxNamesLogged) + " more";
        }

        private static string Describe(Thing t)
        {
            return t.def.defName + "@" + MapLabel(t.MapHeld) + t.Position;
        }

        private static string MapLabel(Map map)
        {
            if (map == null) return "no map";
            return map.Parent != null ? map.Parent.LabelCap.ToString() : "Map " + map.uniqueID;
        }
    }
}
