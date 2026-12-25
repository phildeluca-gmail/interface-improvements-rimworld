using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;
using InterfaceChanges.Utility;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Notes
{
    // One note per pawn, saved with the game, keyed by thingIDNumber
    // (ii-architecture.md section 32). RimWorld constructs it by itself.
    public class PawnNotes : GameComponent
    {
        private Dictionary<int, string> notes = new Dictionary<int, string>();

        public PawnNotes(Game game)
        {
            NoteLine.Reset();
        }

        private static PawnNotes Instance => Current.Game?.GetComponent<PawnNotes>();

        public static string Get(Pawn pawn)
        {
            PawnNotes c = Instance;
            return c != null && c.notes.TryGetValue(pawn.thingIDNumber, out string text) ? text : "";
        }

        // An empty or all-space text removes the note.
        public static void Set(Pawn pawn, string text)
        {
            PawnNotes c = Instance;
            text = XmlText.Clean(text);
            if (c == null || text == Get(pawn))
            {
                return;
            }

            if (text.NullOrEmpty() || text.Trim().Length == 0)
            {
                if (c.notes.Remove(pawn.thingIDNumber))
                {
                    Logger.Info("NOTE cleared: " + pawn.LabelShort);
                }
                return;
            }

            c.notes[pawn.thingIDNumber] = text;
            Logger.Info("NOTE saved: " + pawn.LabelShort + " \"" + text + "\" (" + text.Length + " chars)");
        }

        // Runs before the game's own key handling and before the windows.
        public override void GameComponentOnGUI()
        {
            NoteLine.WatchWhileEditing();
        }

        public override void ExposeData()
        {
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                Prune();
            }

            Scribe_Collections.Look(ref notes, "notes", LookMode.Value, LookMode.Value);
            if (notes == null)
            {
                notes = new Dictionary<int, string>();
            }

            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                CleanLoaded();
            }
        }

        private void CleanLoaded()
        {
            foreach (int id in new List<int>(notes.Keys))
            {
                string cleaned = XmlText.Clean(notes[id]);
                if (cleaned.Trim().Length == 0)
                {
                    notes.Remove(id);
                }
                else
                {
                    notes[id] = cleaned;
                }
            }
        }

        // Drops notes of pawns that no longer exist. A dead pawn inside a corpse
        // is in none of PawnsFinder's lists (MapPawns.AllPawnsUnspawned removes
        // the dead), so corpses are read from the maps and world objects.
        private void Prune()
        {
            if (notes.Count == 0)
            {
                return;
            }

            try
            {
                var alive = new HashSet<int>();
                foreach (Pawn p in PawnsFinder.All_AliveOrDead)
                {
                    alive.Add(p.thingIDNumber);
                }

                var things = new List<Thing>();
                foreach (Map map in Find.Maps)
                {
                    ThingOwnerUtility.GetAllThingsRecursively(map, ThingRequest.ForGroup(ThingRequestGroup.Corpse), things, true, null, true);
                    AddIds(things, alive);
                }

                foreach (WorldObject worldObject in Find.WorldObjects.AllWorldObjects)
                {
                    if (worldObject is IThingHolder holder && !(worldObject is MapParent))
                    {
                        ThingOwnerUtility.GetAllThingsRecursively(holder, things, true, null);
                        AddIds(things, alive);
                    }
                }

                var gone = new List<int>();
                foreach (int id in notes.Keys)
                {
                    if (!alive.Contains(id))
                    {
                        gone.Add(id);
                    }
                }

                foreach (int id in gone)
                {
                    notes.Remove(id);
                }

                if (gone.Count > 0)
                {
                    Logger.Info("NOTE pruned " + gone.Count + " notes for pawns that no longer exist");
                }
            }
            catch (Exception e)
            {
                // Keep every note rather than lose one, and never break the save.
                Logger.Warning("NOTE prune skipped: " + e);
            }
        }

        private static void AddIds(List<Thing> things, HashSet<int> ids)
        {
            for (int i = 0; i < things.Count; i++)
            {
                if (things[i] is Pawn pawn)
                {
                    ids.Add(pawn.thingIDNumber);
                }
                else if (things[i] is Corpse corpse && corpse.InnerPawn != null)
                {
                    ids.Add(corpse.InnerPawn.thingIDNumber);
                }
            }
        }
    }
}
