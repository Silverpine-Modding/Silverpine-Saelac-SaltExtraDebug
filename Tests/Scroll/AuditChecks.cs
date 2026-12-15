using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using BepInEx.Configuration;
using HarmonyLib;
using SaltExtraDebug;
using UnityEngine;

// Exercise startup patches against Silverpine's own Mono and
// game assembly before the isolated UI tests install their mocked callbacks.
internal static class AuditChecks
{
    private static int checks;
    private static Type Patch(string name) => typeof(Plugin).Assembly.GetType("SaltExtraDebug." + name, true);

    internal static int Run()
    {
        var harmony = new Harmony("saltextradebug.tests.audit");
        try
        {
            foreach (Type type in typeof(Plugin).Assembly.GetTypes().Where(t => t.IsDefined(typeof(HarmonyPatch), false)))
            {
                // Detouring Load initializes SerializationManager, which calls
                // native Unity Resources.LoadAll and cannot run in Mono alone.
                if (type == Patch("EndOverviewBeforeLoadPatch"))
                {
                    Check(AccessTools.Method(typeof(SerializationManager), nameof(SerializationManager.Load)) != null,
                        "Save-load target exists; its prefix is exercised in the camera suite.");
                    continue;
                }
                harmony.CreateClassProcessor(type).Patch();
            }
            MethodBase[] patched = harmony.GetPatchedMethods().ToArray();
            Check(patched.Contains(AccessTools.Method(typeof(DebugUI), "Awake")), "Debug activation installed.");
            Check(patched.Contains(AccessTools.Method(typeof(DebugUI), "ShowDebugOptions")), "Main menu installed.");
            Check(!patched.Contains(AccessTools.Method(typeof(Inventory), "Deserialize")), "Save balance is not treated as spending.");
            Check(patched.Contains(AccessTools.Method(typeof(Coinbox), "Pay")), "Native gold spending still protected.");
            Check(!patched.Contains(AccessTools.Method(typeof(Player), "StartLongInteraction"))
                && !patched.Contains(AccessTools.Method(typeof(Inventory), "GetItemWithPredicate"))
                && !patched.Contains(AccessTools.Method(typeof(Inventory), "GetItemsWithPredicate")),
                "No global long-interaction or inventory predicate patch.");
            CheckHarvesting(patched);
            CheckActions();
            CheckOverlay(patched);
            CheckCamera(patched);
            Console.WriteLine($"Audit: {checks} checks; {patched.Length} methods patched without ModTools (save manager modeled separately).");
            return checks;
        }
        finally { harmony.UnpatchSelf(); }
    }

    private static void CheckHarvesting(MethodBase[] patched)
    {
        Type patch = Patch("FreeBuildHarvesting");
        var placement = patched.Where(m => m.DeclaringType.FullName.StartsWith("PlayerAbility_Construct+ConstructionItem")
            && m.Name.Contains("StartPlacementMode")).ToArray();
        Check(placement.SelectMany(m => PatchProcessor.GetCurrentInstructions(m))
            .Count(i => i.Calls(AccessTools.Method(patch, "Interact"))) == 1,
            "Only the construction placement callback redirects its fixed delay.");
        foreach (Type type in new[] { typeof(Tree), typeof(Grass), typeof(QuarryResourceNode),
            typeof(ResinWall), typeof(ResourceNode), typeof(Deconstructable) })
        {
            var target = AccessTools.DeclaredMethod(type, "OnInteract");
            var rewritten = PatchProcessor.GetCurrentInstructions(target);
            var calls = rewritten.Select(i => i.operand).OfType<MethodInfo>()
                .Where(m => m.DeclaringType == patch).Select(m => m.Name).ToArray();
            Check(calls.Count(n => n == "Interact") == (type == typeof(Grass) ? 0 : 1), "Interaction: " + type.Name);
            Check(calls.Count(n => n == "FindTool" || n == "FindTools") == (type == typeof(Deconstructable) ? 0 : 1),
                "Tool lookup: " + type.Name);
        }
        var inventory = new Inventory();
        var tool = new Item { name = "Tool" };
        inventory.items.Add(tool);
        var single = AccessTools.Method(patch, "FindTool");
        var list = AccessTools.Method(patch, "FindTools");
        Predicate<Item> match = candidate => candidate == tool;
        Check(single.Invoke(null, new object[] { inventory, match }) == tool, "Real tool lookup preserves identity.");
        Check(((List<Item>)list.Invoke(null, new object[] { inventory, match })).Single() == tool, "Real tool list is unchanged.");
        inventory.items.Clear();
        Check(single.Invoke(null, new object[] { inventory, match }) == null, "Free Build off preserves missing tool.");
        var setting = AccessTools.Field(typeof(Plugin), "FreeBuildEnabled");
        object original = setting.GetValue(null);
        try
        {
            setting.SetValue(null, Setting(true));
            var interact = (Action<Player, Action, int, Action, Action>)AccessTools.Method(patch, "Interact")
                .CreateDelegate(typeof(Action<Player, Action, int, Action, Action>));
            int steps = 0;
            interact(Player.Instance, () => steps++, 10, () => steps += 10, () => steps++);
            Check(steps == 2, "Instant completion runs only success and cleanup.");
            try
            {
                interact(Player.Instance, () => throw new InvalidOperationException("test"), 10, null, () => steps++);
                throw new Exception("Interaction error swallowed.");
            }
            catch (InvalidOperationException ex) { Check(ex.Message == "test" && steps == 3, "Cleanup survives errors."); }
        }
        finally { setting.SetValue(null, original); }
        var site = PatchProcessor.GetOriginalInstructions(AccessTools.Method(Patch("ConstructionSiteHammerPatch"), "Prefix"));
        Check(site.Any(i => i.Calls(AccessTools.Method(typeof(ConstructionSite), "FinishConstruction")))
            && !site.Any(i => i.Calls(AccessTools.Method(typeof(Player), "StartLongInteraction"))),
            "Ready site completes without queuing an interaction or subscribing to turn events.");
        MethodInfo deposit = AccessTools.Method(typeof(DialogBox), "DisplayTextNoDialog",
            new[] { typeof(string), typeof(DialogOption[]) });
        Check(site.Any(i => i.Calls(deposit)),
            "Existing unfinished sites still offer the deposit dialog.");
    }

    private static ConfigEntry<bool> Setting(bool enabled)
    {
        var setting = (ConfigEntry<bool>)FormatterServices.GetUninitializedObject(typeof(ConfigEntry<bool>));
        typeof(ConfigEntry<bool>).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Single(f => f.FieldType == typeof(bool)).SetValue(setting, enabled);
        return setting;
    }

    private static void CheckActions()
    {
        var reason = (Func<string, string>)AccessTools.Method(Patch("DebugActionSafety"), "UnavailableReason")
            .CreateDelegate(typeof(Func<string, string>));
        var call = AccessTools.Method(AccessTools.Inner(typeof(DebugUI), "DebugAction"), "Call");
        foreach (string name in new[] { "UpdateRelationshipLevelTotalCap", "Misc", "TestExpressions",
            "TriggerNPCFunction", "LeaveDungeonInstance", "BuyShed" })
        {
            Type type = AccessTools.Inner(typeof(DebugUI), "DebugAction_" + name);
            Check(reason(type.Name) != null, "Missing context rejected: " + name);
            call.Invoke(Activator.CreateInstance(type, true), null); // No live list or NPC.
        }
        Check(reason("DebugAction_MaxGold") == null && reason("DebugAction_GenerateCustomItem") == null,
            "World actions and item wizard are not gated.");
        var logs = Enumerable.Repeat<ListUIItem_Generic>(null, 1001).ToList();
        var last = (ListUIItem_Generic)FormatterServices.GetUninitializedObject(typeof(ListUIItem_Generic));
        logs[1000] = last;
        AccessTools.Method(Patch("DebugLogLimit"), "Postfix").Invoke(null, new object[] { logs });
        Check(logs.Count == 900 && logs.Last() == last, "UI log trims oldest entries in batches.");
    }

    private static void CheckOverlay(MethodBase[] patched)
    {
        Type type = Patch("NpcPropertyBoundaryOverlay");
        var poll = PatchProcessor.GetOriginalInstructions(AccessTools.Method(type, "FootprintsChanged"));
        Check(!poll.Any(i => i.operand is MethodInfo m && m.DeclaringType == typeof(Enumerable)),
            "Steady plot checks avoid LINQ materialization and sorting.");
        Check(patched.Contains(AccessTools.Method(typeof(Player), "Start")), "Overlay installation survives startup.");
    }

    private static void CheckCamera(MethodBase[] patched)
    {
        MethodInfo delayed = AccessTools.EnumeratorMoveNext(AccessTools.Method(typeof(CullInvisible), "BadTwoFramesCoroutine"));
        Check(patched.Contains(delayed) && PatchProcessor.GetCurrentInstructions(delayed)
            .Count(i => i.Calls(AccessTools.Method(Patch("WholeTileLoadedVisibility"), "IsVisible"))) == 1,
            "Only the loaded sprite's delayed cull check is redirected.");
        Check(!patched.Contains(AccessTools.Method(typeof(TurfCollider), "CanSeePlayer", new[] { typeof(Transform) })),
            "Overview never changes gameplay sight checks.");
    }

    private static void Check(bool result, string message)
    {
        if (!result) throw new Exception(message);
        checks++;
    }
}
