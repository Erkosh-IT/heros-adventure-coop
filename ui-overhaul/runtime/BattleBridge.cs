using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using HerosAdventureCoop.Ui;
using UnityEngine;

namespace HerosAdventureCoop.UiIntegration;

// Owns only the Join view. The pinned pilot validates snapshots and remains the sole
// owner of encounter/ticket validation, packet submission and native combat actions.
internal static class BattleBridge
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic |
        BindingFlags.Instance | BindingFlags.Static;
    private static MethodInfo read, label;
    private static FieldInfo ticket, options, turnText, status, terminal, enemyName;
    private static Func<IUiSkin> skin;
    private static Func<bool> blocked;
    private static Action<string> log;
    private static Func<Guid,string,string,bool> submit;
    private static BattlePresenter presenter;
    private static JoinActionBar bar;
    private static Guid lastEncounter;
    private static string lastState, lastGate;
    private static Rect safeArea;
    private static int width, height;
    private static long expires;
    private static bool failed;
    internal static bool Active { get; private set; }

    private sealed class Sink : IBattleIntentSink
    {
        public bool Submit(BattleIntent value)
        {
            if (!Active || blocked() || submit == null || value.Encounter != lastEncounter) return false;
            bool sent = submit(value.Encounter,value.Ticket,value.Command);
            log($"Battle UI submit accepted={sent} command={value.Command}");
            return sent;
        }
    }

    internal static void Install(Harmony harmony, Assembly pilot, Func<IUiSkin> nativeSkin,
        Func<bool> modalBlocked, Action<string> logger)
    {
        skin = nativeSkin; blocked = modalBlocked; log = logger;
        var panel = pilot.GetType("HerosAdventureCoop.JoinBattlePanel",true);
        var model = pilot.GetType("HerosAdventureCoop.JoinBattleView",true);
        FieldInfo Field(string name) => model.GetField(name,All) ?? throw new MissingFieldException(model.FullName,name);
        read = model.GetMethod("Read",All) ?? throw new MissingMethodException("JoinBattleView.Read");
        label = model.GetMethod("CommandLabel",All) ?? throw new MissingMethodException("JoinBattleView.CommandLabel");
        ticket=Field("Ticket"); options=Field("Options"); turnText=Field("Turn"); status=Field("Status");
        terminal=Field("Terminal"); enemyName=Field("EnemyName");
        var tick = panel.GetMethod("Tick",All);
        var dispose = panel.GetMethod("Dispose",All);
        if (tick == null || dispose == null) throw new MissingMethodException("JoinBattlePanel lifecycle");
        harmony.Patch(tick,prefix:new HarmonyMethod(typeof(BattleBridge),nameof(Tick)));
        harmony.Patch(dispose,prefix:new HarmonyMethod(typeof(BattleBridge),nameof(Stop)));
    }

    private static bool Tick(Guid __0, string __1, string __2, string __3, Func<Guid,string,string,bool> __4)
    {
        if (failed) return true;
        try
        {
            Refresh(__0, __0 == Guid.Empty ? __2 : __1, __3, __4);
            return false;
        }
        catch(Exception error)
        {
            Stop();
            failed = true;
            log("Compact battle UI failed; legacy view restored: " + error);
            return true;
        }
    }

    private static void Refresh(Guid encounter,string sample,string gate,Func<Guid,string,string,bool> request)
    {
        if (string.IsNullOrEmpty(sample)) { if (bar != null || lastState != null) Stop(); return; }
        submit = request;
        bool changed = sample != lastState || gate != lastGate || encounter != lastEncounter;
        if (!changed && expires != 0 && Environment.TickCount64 >= expires)
        {
            Active=false;
            bar?.SetBlocked(true);
            return;
        }
        if (changed)
        {
            var view = read.Invoke(null,new object[]{encounter,sample,gate});
            if (view == null || (encounter == Guid.Empty && !(bool)terminal.GetValue(view)))
            {
                Stop(); lastState=sample; lastGate=gate; lastEncounter=encounter; return;
            }
            if (bar == null)
            {
                var assets=skin();
                if (assets == null) return;
                presenter = new BattlePresenter(new Sink());
                bar = new JoinActionBar();
                bar.Configure(presenter,assets);
            }
            if (encounter != Guid.Empty && lastEncounter != encounter) expires=0;
            lastState=sample; lastGate=gate; lastEncounter=encounter;
            string title=(string)turnText.GetValue(view);
            bool ended=(bool)terminal.GetValue(view);
            if (ended && expires == 0) expires=Environment.TickCount64+6500;
            if (!ended) expires=0;
            string offer=(string)ticket.GetValue(view), phase=(string)status.GetValue(view);
            var state = ended ? (title=="Victory" ? BattleState.Victory : BattleState.Defeat)
                : offer != null ? BattleState.JoinTurn
                : phase.StartsWith("Action submitted",StringComparison.Ordinal) ? BattleState.Applying
                : phase.StartsWith("Action on hold",StringComparison.Ordinal) ? BattleState.Held
                : phase.StartsWith("Host confirmed your action",StringComparison.Ordinal) ? BattleState.Confirmed
                : BattleState.HostTurn;
            using var doc=JsonDocument.Parse(sample);
            int hh=0,he=0,jh=0,je=0,eh=0,ee=0; bool joinPresent=false, hostSeen=false, enemySeen=false, enemyAliveSeen=false;
            foreach(var row in doc.RootElement.GetProperty("actors").EnumerateArray())
            {
                int id=row[0].GetInt32(), team=row[2].GetInt32(), hp=row[6].GetInt32(), ep=row[8].GetInt32(), alive=row[15].GetInt32();
                if (team==1)
                {
                    if (!enemySeen || (!enemyAliveSeen && alive==1)) { eh=hp; ee=ep; enemySeen=true; enemyAliveSeen=alive==1; }
                }
                else if (id==-1) { jh=hp; je=ep; joinPresent=true; }
                else if (!hostSeen) { hh=hp; he=ep; hostSeen=true; }
            }
            var choices=new List<BattleChoice>();
            string foe=(string)enemyName.GetValue(view);
            foreach (var cmd in ((string[])options.GetValue(view)).OrderBy(c=>c.StartsWith("attack:",StringComparison.Ordinal)?0:c=="wait"?1:2))
            {
                var parts=cmd.Split(':');
                string display=(string)label.Invoke(view,new object[]{cmd});
                int? id=null, rank=null, cost=null, target=null;
                if(parts[0]=="attack")
                {
                    target=int.Parse(parts[1],System.Globalization.CultureInfo.InvariantCulture);
                    if(parts.Length==3)
                    {
                        id=int.Parse(parts[2],System.Globalization.CultureInfo.InvariantCulture);
                        var learned=NativeUiSkin.GetOwnedSkill(id.Value);
                        if(learned!=null)
                        {
                            rank=learned.Level; cost=learned.GetRealEpCost();
                            if(!string.IsNullOrWhiteSpace(learned.KungfuName))
                                display=$"{learned.KungfuName} {rank} → {foe}";
                        }
                    }
                }
                choices.Add(new BattleChoice(cmd,id,rank,target,display,id.HasValue?"skill:"+id:null,true,null,cost));
            }
            var actor=doc.RootElement.GetProperty("turn");
            presenter.SetSnapshot(new BattleSnapshot(encounter,offer,choices,hh,he,jh,je,eh,ee,
                actor.ValueKind==JsonValueKind.Number?actor.GetInt32():0,state,ended?title:null){JoinPresent=joinPresent});
            bar.TurnLabel=phase.StartsWith("F10",StringComparison.Ordinal)?title+" · "+phase:title;
            bar.EnemyLabel=foe;
            Active=true;
        }
        if (bar==null || !Active) return;
        bar.SetBlocked(blocked());
        if(changed || width!=Screen.width || height!=Screen.height || safeArea!=Screen.safeArea)
        {
            width=Screen.width; height=Screen.height; safeArea=Screen.safeArea;
            bar.Repaint();
        }
    }

    internal static void Stop()
    {
        bar?.Dispose(); bar=null; presenter=null; submit=null; Active=false;
        lastState=lastGate=null; lastEncounter=Guid.Empty; expires=0;
    }
}
