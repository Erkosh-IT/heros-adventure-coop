using System;

using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;

namespace HerosAdventureCoop;

internal static class JoinBattlePanel
{
    private static readonly Color Ink = new(.075f, .098f, .115f, .98f);
    private static readonly Color Paper = new(.955f, .939f, .862f, 1);
    private static readonly Color Gold = new(1f, .80f, .43f, 1);
    private static readonly Color Accent = new(.10f, .34f, .32f, 1);
    private static GameObject canvas, panel, buttonObject;
    private static Font font;
    private static Text turn, hostRow, joinRow, enemyRow, status;
    private static Guid shownEncounter;
    private static GameObject previous, next;
    private static int selection;
    private static string lastState, lastGate, activeTicket;
    private static bool terminal, failed;
    private static long until;
    private static Func<Guid, string, string, bool> send;

    internal static void Tick(Guid encounter, string state, string completed, string gate, Func<Guid,string,string,bool> request)
    {
        if (failed) return;
        try
        {
            bool closed = encounter == Guid.Empty;
            string sample = closed ? completed : state;
            if (string.IsNullOrEmpty(sample))
            {
                if (canvas) Hide();
                shownEncounter = Guid.Empty;
                lastState = lastGate = null;
                terminal = false;
                return;
            }
            send = request;
            if (closed && terminal && sample == lastState && Environment.TickCount64 >= until)
            {
                if (canvas) Hide();
                return;
            }
            // Request telemetry contains mutable counters. The caller supplies only
            // the local action gate JSON and the accepted native state for this view.
            if (encounter == shownEncounter && sample == lastState && gate == lastGate) return;
            var model = JoinBattleView.Read(encounter, sample, gate);
            shownEncounter = encounter;
            lastState = sample;
            lastGate = gate;
            if (model == null || (closed && !model.Terminal))
            {
                Hide();
                return;
            }
            if (!canvas) Build();
            if (model.Terminal && !terminal) until = Environment.TickCount64 + 10000;
            terminal = model.Terminal;
            turn.text = model.Turn;
            hostRow.text = model.Host;
            joinRow.text = model.Join;
            enemyRow.text = model.Enemy;
            status.text = model.Status;
            BindOptions(encounter, model);
        }
        catch (Exception error)
        {
            Dispose();
            failed = true;
            BepInEx.Logging.Logger.CreateLogSource("Co-op battle panel").LogError("Join panel disabled: " + error);
        }
    }

    private static RectTransform Place(GameObject obj, Transform parent, float left, float bottom, float right, float top)
    {
        obj.transform.SetParent(parent, false);
        var rect = obj.AddComponent<RectTransform>();
        rect.anchorMin = new Vector2(left,bottom);
        rect.anchorMax = new Vector2(right,top);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return rect;
    }

    private static RawImage Fill(GameObject obj, Color color)
    {
        var fill = obj.AddComponent<RawImage>();
        fill.texture = Texture2D.whiteTexture;
        fill.color = color;
        fill.raycastTarget = true;
        return fill;
    }

    private static Text Label(Transform parent, string name, float left, float bottom, float right, float top, int size, Color color)
    {
        var obj = new GameObject(name);
        Place(obj,parent,left,bottom,right,top);
        var label = obj.AddComponent<Text>();
        label.font = font;
        label.color = color;
        label.fontSize = size;
        label.resizeTextForBestFit = true;
        label.resizeTextMinSize = 9;
        label.resizeTextMaxSize = size;
        label.supportRichText = false;
        label.alignment = TextAnchor.MiddleLeft;
        label.raycastTarget = false;
        return label;
    }

    private static void Build()
    {
        font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        if (!font) throw new InvalidOperationException("Missing battle panel font");
        canvas = new GameObject("CoopBattle101.Join");
        UnityEngine.Object.DontDestroyOnLoad(canvas);
        var layer = canvas.AddComponent<Canvas>();
        layer.renderMode = RenderMode.ScreenSpaceOverlay;
        layer.sortingOrder = 32001;
        canvas.AddComponent<GraphicRaycaster>();
        panel = new GameObject("Battle");
        Place(panel,canvas.transform,.56f,.41f,.965f,.93f);
        Fill(panel,Ink);
        Label(panel.transform,"Title",.05f,.84f,.96f,.98f,24,Gold).text = "Cooperative battle";
        turn = Label(panel.transform,"Turn",.05f,.66f,.96f,.84f,32,Paper);
        hostRow = Label(panel.transform,"Host",.05f,.54f,.96f,.66f,21,Paper);
        joinRow = Label(panel.transform,"Join",.05f,.42f,.96f,.54f,21,Paper);
        enemyRow = Label(panel.transform,"Enemy",.05f,.30f,.96f,.42f,21,Paper);
        status = Label(panel.transform,"Status",.05f,.02f,.96f,.14f,17,Paper);
    }

    private static GameObject CommandButton(string name, string text, float left, float right)
    {
        var obj = new GameObject(name);
        Place(obj,panel.transform,left,.15f,right,.285f);
        var fill = Fill(obj,Accent);
        var button = obj.AddComponent<Button>();
        button.targetGraphic = fill;
        var label = Label(obj.transform,"Label",0,0,1,1,19,Paper);
        label.alignment = TextAnchor.MiddleCenter;
        label.text = text;
        return obj;
    }

    private static void BindOptions(Guid encounter, JoinBattleView model)
    {
        if (model.Ticket == activeTicket && (activeTicket == null || buttonObject)) return;
        RemoveButton();
        if (model.Ticket == null || model.Options.Length == 0) return;
        activeTicket = model.Ticket;
        selection = 0;
        var ticket = activeTicket;
        void Show()
        {
            if (shownEncounter != encounter || activeTicket != ticket) return;
            DestroyControl(ref buttonObject);
            string cmd = model.Options[selection];
            string kind = cmd.StartsWith("move:", StringComparison.Ordinal) ? "Move" :
                cmd.StartsWith("attack:", StringComparison.Ordinal) ? "Attack" : "Wait";
            buttonObject = CommandButton("CoopBattle101."+kind, model.CommandLabel(cmd),.18f,.80f);
            buttonObject.GetComponent<Button>().onClick.AddListener((UnityAction)(Action)(() =>
            {
                if (shownEncounter != encounter || activeTicket != ticket || send == null || !send(encounter,ticket,cmd)) return;
                RemoveButton();
                if (status) status.text = "Action submitted. Awaiting Host.";
            }));
            if (model.Options.Length > 1)
                status.text = FormattableString.Invariant($"Action {selection+1} of {model.Options.Length}");
        }
        if (model.Options.Length > 1)
        {
            previous = CommandButton("CoopBattle101.Previous","<",.05f,.16f);
            next = CommandButton("CoopBattle101.Next",">",.82f,.93f);
            void Select(int delta)
            {
                if (shownEncounter != encounter || activeTicket != ticket) return;
                selection = (selection + delta + model.Options.Length) % model.Options.Length;
                Show();
            }
            previous.GetComponent<Button>().onClick.AddListener((UnityAction)(Action)(()=>Select(-1)));
            next.GetComponent<Button>().onClick.AddListener((UnityAction)(Action)(()=>Select(1)));
        }
        Show();
    }

    private static void DestroyControl(ref GameObject obj)
    {
        if(obj) { obj.SetActive(false); UnityEngine.Object.Destroy(obj); }
        obj = null;
    }

    private static void RemoveButton()
    {
        activeTicket = null;
        DestroyControl(ref buttonObject);
        DestroyControl(ref previous);
        DestroyControl(ref next);
    }
    private static void Hide()
    {
        send = null;
        RemoveButton();
        if (canvas)
        {
            canvas.SetActive(false);
            UnityEngine.Object.Destroy(canvas);
        }
        canvas = panel = null;
        turn = hostRow = joinRow = enemyRow = status = null;
        font = null;
    }

    internal static void Dispose()
    {
        Hide();
        lastState = lastGate = null;
        shownEncounter = Guid.Empty;
        terminal = failed = false;
        until = 0;
    }
}
