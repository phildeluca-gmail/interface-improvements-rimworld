using InterfaceChanges.Core;
using RimWorld;
using UnityEngine;
using Verse;
using Logger = InterfaceChanges.Utility.Logger;

namespace InterfaceChanges.Notes
{
    // The note line at the bottom of the inspect pane, and its editing
    // (ii-architecture.md section 32). Drawn from SelectionNamesPatch.
    public static class NoteLine
    {
        private const int NoteMaxLength = 30;
        private const float LineHeight = 22f;
        private const float Margin = 12f;      // InspectPaneUtility.PaneInnerMargin
        private const float BottomGap = 6f;
        private const string ControlName = "IINote";

        private static Pawn editing;
        private static string buffer = "";
        private static bool focused;           // the box has had the keyboard at least once
        private static Rect screenRect;        // the box in UI coordinates

        // A new game: forget the edit of the last one.
        public static void Reset()
        {
            editing = null;
            buffer = "";
            focused = false;
        }

        public static void Draw(Rect inRect, Thing selected)
        {
            if (!InterfaceChangesMod.Settings.pawnNoteEnabled)
            {
                return;
            }

            Rect rect = new Rect(Margin, inRect.yMax - BottomGap - LineHeight, inRect.width - Margin * 2f, LineHeight);
            if (selected is Pawn pawn)
            {
                if (editing == pawn)
                {
                    DrawBox(rect);
                }
                else
                {
                    DrawLabel(rect, PawnNotes.Get(pawn));
                    Widgets.DrawHighlightIfMouseover(rect);
                    if (Widgets.ButtonInvisible(rect))
                    {
                        Begin(pawn);
                    }
                }
            }
            else if (selected is Corpse corpse && corpse.InnerPawn != null)
            {
                // Shown only: the order says the note stays, not that it is edited here.
                string note = PawnNotes.Get(corpse.InnerPawn);
                if (note.Length > 0)
                {
                    DrawLabel(rect, note);
                }
            }
        }

        private static void DrawLabel(Rect rect, string note)
        {
            GameFont oldFont = Text.Font;
            TextAnchor oldAnchor = Text.Anchor;
            bool oldWrap = Text.WordWrap;
            Color oldColor = GUI.color;
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleLeft;
            Text.WordWrap = false;
            if (note.Length == 0)
            {
                GUI.color = Color.gray;
            }
            Widgets.Label(rect, note.Length == 0 ? "Add note" : note);
            GUI.color = oldColor;
            Text.Font = oldFont;
            Text.Anchor = oldAnchor;
            Text.WordWrap = oldWrap;
        }

        private static void DrawBox(Rect rect)
        {
            screenRect = rect;
            screenRect.position += InspectWindow.windowRect.position;

            Event e = Event.current;
            if (e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter))
            {
                e.Use();
                Save(null);
                return;
            }
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                e.Use();
                Logger.Info("NOTE edit cancelled: " + editing.LabelShort);
                End();
                return;
            }

            GameFont oldFont = Text.Font;
            Text.Font = GameFont.Small;
            GUI.SetNextControlName(ControlName);
            // GUI.TextField cuts typing and paste at the length. Widgets.TextField
            // with a length would refuse an over-long paste altogether.
            buffer = GUI.TextField(rect, buffer, NoteMaxLength, Text.CurTextFieldStyle);
            Text.Font = oldFont;

            bool hasFocus = GUI.GetNameOfFocusedControl() == ControlName;
            if (hasFocus)
            {
                focused = true;
            }
            else if (!focused)
            {
                GUI.FocusControl(ControlName);
            }
            else if (Event.current.type == EventType.Repaint)
            {
                Save("focus lost");
            }
        }

        private static MainTabWindow InspectWindow => MainButtonDefOf.Inspect.TabWindow;

        private static void Begin(Pawn pawn)
        {
            editing = pawn;
            buffer = PawnNotes.Get(pawn);
            focused = false;
            screenRect = Rect.zero;
            // Stops WASD moving the camera while typing.
            InspectWindow.preventCameraMotion = true;
            Logger.Info("NOTE edit begun: " + pawn.LabelShort);
        }

        // Saves and ends the edit. reason is null for Enter.
        private static void Save(string reason)
        {
            Pawn pawn = editing;
            if (reason != null)
            {
                Logger.Info("NOTE edit ended: " + pawn.LabelShort + " " + reason);
            }
            PawnNotes.Set(pawn, buffer);
            End();
        }

        private static void End()
        {
            editing = null;
            buffer = "";
            focused = false;
            InspectWindow.preventCameraMotion = false;
            UI.UnfocusCurrentControl();
        }

        // From GameComponentOnGUI, which runs even when the pane is not drawn.
        public static void WatchWhileEditing()
        {
            if (editing == null)
            {
                return;
            }

            Thing selected = Find.Selector.SingleSelectedThing;
            if (selected != editing || Find.MainTabsRoot.OpenTab != MainButtonDefOf.Inspect)
            {
                Save("selection changed");
                return;
            }

            Event e = Event.current;
            if (!Find.WindowStack.GetsInput(InspectWindow)
                || (e.rawType == EventType.MouseDown && !screenRect.Contains(UI.MousePositionOnUIInverted)))
            {
                Save("focus lost");
                return;
            }

            // The inspect pane does not absorb input, so a space or a digit
            // typed in the box would also pause or change speed. Using the key
            // here hides it from those; the pane still receives it, as a
            // dialog's text box does.
            if (e.type == EventType.KeyDown)
            {
                e.Use();
            }
        }
    }
}
