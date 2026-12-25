using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace A3
{
    // Level menu, rules and controls, "level complete" page, and the line with the next step.
    public partial class A3UI
    {
        Window levelWin, doneWin; TMP_Text goalHead, goalText; readonly List<TMP_Text> ticks = new List<TMP_Text>(); TMP_Text doneHead; Image goalBack; GameObject[] onlyLater;

        void BuildLevels()
        {
            goalBack = UIKit.Img("GoalBack", root, new Vector2(0.5f, 1f), new Vector2(0, -147), new Vector2(900, 92), new Color(0.02f, 0.04f, 0.08f, 0.62f), A3Sprites.Rounded); goalBack.type = Image.Type.Sliced; goalBack.pixelsPerUnitMultiplier = 2.2f; goalBack.enabled = false;
            goalHead = UIKit.Txt("GoalHead", root, new Vector2(0.5f, 1f), new Vector2(0, -128), new Vector2(1200, 28), "", 20, TextAlignmentOptions.Center, HudCyan, true);
            goalText = UIKit.Txt("GoalText", root, new Vector2(0.5f, 1f), new Vector2(0, -164), new Vector2(1500, 40), "", 30, TextAlignmentOptions.Center, Color.white, true);
            goalHead.characterSpacing = 3f; AddShadow(goalHead); AddShadow(goalText);

            var w = levelWin = MakeWindow("Levels", "PILOT TRAINING", "AIRCRAFT TRAINING CENTER", "Choose a level to begin");
            TabItem(w, "Levels", "Levels"); TabItem(w, "Rules", "Rules"); TabItem(w, "Controls", "Controls");
            var p = Page(w, "Levels");
            Section(p, "Choose your aircraft", 0);
            for (int i = 0; i < 2; i++)
            {
                int n = i; string key = i == 0 ? "level_cessna" : "level_r44";
                Tile(p, i * 510, 52, 490, key, i == 0 ? "Level 1: Cessna 172" : "Level 2: R44 Helicopter", i == 0 ? "Take off, climb and land on the runway" : "Lift off, fly out and land on the helipad",
                     () => A3Levels.Instance && A3Levels.Instance.chosen == n, () => { if (A3Levels.Instance) A3Levels.Instance.chosen = n; });
            }
            int before = p.childCount;
            Section(p, "Or", 450);
            Tile(p, 0, 502, 232, "action_air", "Continue", "Back to where you were", () => false, () => A3Levels.Instance.KeepFlying());
            onlyLater = new GameObject[p.childCount - before]; for (int i = 0; i < onlyLater.Length; i++) onlyLater[i] = p.GetChild(before + i).gameObject;
            var r = Page(w, "Rules");
            Section(r, "How the training works", 0);
            string[] rules =
            {
                "Each level has 5 steps. The next step is always shown at the top.",
                "Finish the steps in order. There is no score and no time limit.",
                "Walk with the left stick. Turn 30\u00B0 at a time with the right stick.",
                "Point at a menu and pull the right trigger to choose.",
                "Hold things with the grip: door handles, yoke, throttle, flaps, helicopter controls.",
                "Walls, doors and parked aircraft are solid. The view goes dark if your head goes into a wall.",
                "If you crash you start again in the air. Nothing is lost.",
                "Feeling dizzy? Press the menu button to pause and look at something that doesn't move."
            };
            for (int i = 0; i < rules.Length; i++)
            {
                Box("Dot" + i, r, 4, 70 + i * 62, 10, 10, MAccent, A3Sprites.Circle);
                MTxt("Rule" + i, r, 34, 52 + i * 62, 960, 46, rules[i], 20, MText);
            }
            VrControls(Page(w, "VR Controls")); DesktopControls(Page(w, "Controls"));
            for (int i = 0; i < 5; i++) { int n = i; PlanRow(w, i, "Step " + (i + 1), () => A3Levels.Instance ? A3Levels.Instance.levels[A3Levels.Instance.chosen].steps[n].name : ""); }
            PrimaryButton(w, "START LEVEL", () => A3Levels.Instance.StartLevel(A3Levels.Instance.chosen));
            ShowPage(w, "Levels"); w.root.SetActive(false);

            w = doneWin = MakeWindow("Level Complete", "LEVEL COMPLETE", "AIRCRAFT TRAINING CENTER", "Well flown");
            p = Page(w, "Done");
            doneHead = MTxt("DoneHead", p, 0, 0, 980, 54, "", 40, MText, true);
            Section(p, "What you practised", 84);
            for (int i = 0; i < 5; i++)
            {
                var b = Box("Tick" + i, p, 0, 142 + i * 60, 34, 34, MAccent, A3Sprites.Circle); Box("TickDot", b.transform, 11, 11, 12, 12, Color.white, A3Sprites.Circle);
                ticks.Add(MTxt("Done" + i, p, 54, 136 + i * 60, 900, 46, "", 24, MText));
            }
            Section(p, "Or", 470);
            Tile(p, 0, 522, 232, "level_menu", "Level menu", "Choose any level", () => false, () => A3Levels.Instance.ToLevelMenu());
            Tile(p, 256, 522, 232, "action_air", "Continue", "Free flight, no steps", () => false, () => A3Levels.Instance.KeepFlying());
            for (int i = 0; i < 5; i++) { int n = i; PlanRow(w, i, "Step " + (i + 1), () => A3Levels.Instance ? NextLevel.steps[n].name : ""); }
            PrimaryButton(w, "NEXT LEVEL", () => A3Levels.Instance.StartNext());
            foreach (var x in new[] { levelWin, doneWin }) x.frame.Find("Plan").Find("PlanHdr").GetComponent<TMP_Text>().text = x == levelWin ? "TRAINING PLAN" : "NEXT";
            w.pages["Done"].SetActive(true); w.root.SetActive(false);
            // the partner's menu icons would push these titles aside: a button that already has a child with this name is left alone
            foreach (var x in new[] { levelWin, doneWin }) foreach (var bt in x.root.GetComponentsInChildren<Button>(true)) { var mark = new GameObject("Menu Icon", typeof(RectTransform)); mark.transform.SetParent(bt.transform, false); mark.SetActive(false); }
        }
        A3Levels.Level NextLevel => A3Levels.Instance.levels[(Mathf.Max(0, A3Levels.Instance.Current) + 1) % A3Levels.Instance.levels.Length];

        public void ShowGoal(string head, string text)
        {
            if (goalHead.text != (head ?? "")) goalHead.text = head ?? "";
            if (goalText.text == (text ?? "")) return;
            goalText.text = text ?? ""; goalBack.enabled = goalText.text != "";
            if (goalBack.enabled) goalBack.rectTransform.sizeDelta = new Vector2(Mathf.Max(goalText.GetPreferredValues(goalText.text).x, goalHead.GetPreferredValues(goalHead.text).x) + 70f, 92f);
        }

        public void ShowLevels(bool menu, bool complete)
        {
            if (menu || complete) { EnsureEventSystem(); SetPrompt(""); SetHint(""); }
            levelWin.root.SetActive(menu); doneWin.root.SetActive(complete);
            if (menu) { ShowPage(levelWin, "Levels"); foreach (var g in onlyLater) g.SetActive(A3Levels.Active); }
            if (complete)
            {
                var l = A3Levels.Instance.levels[A3Levels.Instance.Current];
                doneHead.text = $"{l.title}: {l.aircraft}";
                for (int i = 0; i < ticks.Count; i++) ticks[i].text = l.steps[i].name;
            }
            if (menu || complete) RefreshMenus();
        }

        void RefreshLevels()
        {
            if (!A3Levels.Instance) return;
            void Fill(Window w, A3Levels.Level l)
            {
                w.planPic.texture = Picture(l.picture); w.planTitle.text = l.title; w.planSub.text = l.aircraft + (l.completed ? "  \u00B7  completed" : "");
                foreach (var row in w.rows) row.val.text = row.get();
            }
            Fill(levelWin, A3Levels.Instance.levels[A3Levels.Instance.chosen]); Fill(doneWin, NextLevel);
        }

        // The controllers' buttons. In the headset this page takes the place of the keyboard one.
        void VrControls(RectTransform p)
        {
            void Row(float x, float y, string button, string what)
            {
                float kw = Mathf.Max(46f, 22f + 9.6f * button.Length);
                var chip = Box("Btn " + button, p, x, y, kw, 40, new Color(1, 1, 1, 0.08f), A3Sprites.Rounded, 3.4f);
                Box("Edge", chip.transform, 0, 0, kw, 40, new Color(1, 1, 1, 0.14f), A3Sprites.RoundedOutline, 3.4f);
                MTxt("K", chip.transform, 0, 0, kw, 40, button, 15, MText, true, TextAlignmentOptions.Center, 1f);
                MTxt("What " + what, p, x + 190, y, 300, 40, what, 16, MText2);
            }
            Section(p, "Walking", 0);
            Row(0, 52, "Left stick", "Walk");                       Row(500, 52, "Right stick", "Turn 30\u00B0");
            Row(0, 102, "Grip", "Hold a door handle");              Row(500, 102, "A", "Open a door, get in");
            Section(p, "Both aircraft", 170);
            Row(0, 222, "Grip", "Hold the controls");               Row(500, 222, "A", "Get out (when stopped)");
            Row(0, 272, "B", "Centre the seat");                    Row(500, 272, "Trigger + B", "View from outside");
            Row(0, 322, "Menu", "Pause");                           Row(500, 322, "Right stick click", "Help card");
            Section(p, "Level 1: Cessna", 390);
            Row(0, 442, "Right stick", "Roll and pitch");           Row(500, 442, "Left stick", "Rudder and throttle");
            Row(0, 492, "X", "Flaps down");                         Row(500, 492, "Y", "Flaps up");
            Row(0, 542, "Left trigger", "Brakes");                  Row(500, 542, "Left stick click", "Engine on / off");
            Section(p, "Level 2: Helicopter", 610);
            Row(0, 662, "Right stick", "Cyclic");                   Row(500, 662, "Left stick", "Pedals and collective");
            Row(0, 712, "X", "Engine on / off");                    Row(500, 712, "Y", "Rotor brake");
        }
    }
}
