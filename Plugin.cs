using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BrigadePartyStats;

[BepInPlugin(Id, "Brigade Party Stats", "1.0.5")]
public sealed class Plugin : BasePlugin
{
    private const string Id = "slikfoul.BrigadePartyStats";
    private static ManualLogSource log;
    private static StatPanelShower owner;
    private static PartyColumns columns;
    private static GameplayPlayerManager players;
    private static LuckSync luckSync;
    private static bool panelOpen;
    private static bool disabledForPanel;
    private static float nextRefresh;

    public override void Load()
    {
        log = Log;
        luckSync = new LuckSync(log);
        new Harmony(Id).PatchAll(typeof(Plugin));
        Log.LogInfo("Party columns are ready for the in-run player stats panel.");
    }

    [HarmonyPostfix, HarmonyPatch(typeof(GameplayPlayerIdentity), nameof(GameplayPlayerIdentity.Update))]
    private static void UpdateLuck(GameplayPlayerIdentity __instance)
    {
        luckSync.Update(__instance);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(GameplayPlayerIdentity), nameof(GameplayPlayerIdentity.OnNetworkDespawn))]
    private static void RemoveLuck(GameplayPlayerIdentity __instance)
    {
        luckSync.OnDespawn(__instance);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(PlayerStatEntry), nameof(PlayerStatEntry.Set), typeof(StatType), typeof(string), typeof(Sprite))]
    private static void RoundLocalStat(PlayerStatEntry __instance)
    {
        var text = __instance.valueText;
        if (text != null)
            PartyColumns.SetValue(text, text.text);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(StatPanelShower), nameof(StatPanelShower.Update))]
    private static void UpdateStats(StatPanelShower __instance)
    {
        var panel = __instance.playerStatsPanel;
        bool visible = __instance.statsAreBeingShown && panel != null && panel.gameObject.activeInHierarchy;
        if (!visible)
        {
            if (owner == __instance) Hide();
            return;
        }

        if (owner != __instance)
        {
            Hide();
            owner = __instance;
            columns = null;
            players = null;
            disabledForPanel = false;
        }

        float now = Time.unscaledTime;
        if (disabledForPanel || (panelOpen && now < nextRefresh))
            return;
        panelOpen = true;
        nextRefresh = now + 0.35f;

        try
        {
            if (players == null) players = Object.FindObjectOfType<GameplayPlayerManager>();
            if (players == null || players.Identities == null) return;

            var spawned = new List<GameplayPlayerIdentity>();
            foreach (var player in players.Identities)
            {
                if (player != null && player.IsSpawned)
                    spawned.Add(player);
            }

            var roster = spawned
                .OrderByDescending(player => player.IsOwner)
                .ThenBy(player => player.OwnerClientId)
                .ToArray();
            if (roster.Length < 2 || !roster[0].IsOwner)
            {
                columns?.Hide();
                return;
            }

            columns ??= new PartyColumns(panel);
            columns.Show(roster.Select(ReadPlayer).ToArray());
        }
        catch (Exception error)
        {
            Hide();
            disabledForPanel = true;
            log.LogWarning($"Party stat panel could not be updated: {error}");
        }
    }

    private static PartyMember ReadPlayer(GameplayPlayerIdentity player)
    {
        var values = new Dictionary<StatType, string>();
        // ImprovementsManager applies character modifiers to the matching identity on clients and host.
        // The local column is updated by the game's existing stat panel.
        if (!player.IsOwner && player.stats != null && player.stats.characterStats != null)
        {
            foreach (var stat in player.stats.GetPlayerStats())
            {
                if (stat != null)
                    values[stat.StatType] = stat.ToString();
            }
        }

        if (!player.IsOwner && luckSync.TryGetLuck(player, out int luck))
            values[StatType.Luck] = luck.ToString();

        return new PartyMember(player.GetDisplayName(), values);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(StatPanelShower), nameof(StatPanelShower.OnDisable))]
    private static void PanelDisabled(StatPanelShower __instance)
    {
        if (owner == __instance) Hide();
    }

    [HarmonyPostfix, HarmonyPatch(typeof(StatPanelShower), nameof(StatPanelShower.OnDestroy))]
    private static void PanelDestroyed(StatPanelShower __instance)
    {
        if (owner != __instance) return;
        Hide();
        columns = null;
        owner = null;
        players = null;
    }

    private static void Hide()
    {
        if (!panelOpen) return;
        columns?.Hide();
        panelOpen = false;
    }
}
