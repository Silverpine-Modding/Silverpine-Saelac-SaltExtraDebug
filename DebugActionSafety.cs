using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace SaltExtraDebug;

// These native actions also appear when opening O outside a conversation.
// Check before Call closes the list, so a rejected action leaves it usable.
[HarmonyPatch]
internal static class DebugActionSafety
{
    private static MethodBase TargetMethod() =>
        AccessTools.DeclaredMethod(AccessTools.Inner(typeof(DebugUI), "DebugAction"), "Call");

    private static bool Prefix(object __instance)
    {
        string reason = UnavailableReason(__instance.GetType().Name);
        if (reason == null) return true;
        if (UpperNotificationUI.Instance != null) UpperNotificationUI.Instance.OneOff(reason);
        return false;
    }

    internal static string UnavailableReason(string action)
    {
        switch (action)
        {
            case "DebugAction_UpdateRelationshipLevelTotalCap":
            case "DebugAction_TestExpressions":
            case "DebugAction_TriggerNPCFunction":
            case "DebugAction_Misc":
                if (NeuralNPC.currentActiveDialogNeuralNPC == null || DialogBox.Instance == null
                    || !DialogBox.Instance.isOpen)
                    return "Start a conversation with an NPC before using this action.";
                break;
            case "DebugAction_LeaveDungeonInstance":
                if (DungeonExit.Instance == null || DungeonGenerationManager.Instance == null
                    || !DungeonGenerationManager.Instance.playerInInstance)
                    return "There is no active dungeon exit.";
                break;
            case "DebugAction_BuyShed":
                if (!NeuralNPC.neuralNPCs.TryGetValue(NPCName.Gareth, out var seller) || seller == null
                    || seller.GetComponent<CustomNeuralFunctionCallsShedSale>() == null)
                    return "The shed seller is unavailable.";
                break;
        }
        return null;
    }
}

// Each native log row captures its full message and stack trace. Bound the
// in-memory viewer only, in batches; Unity/BepInEx log output is untouched.
[HarmonyPatch(typeof(DebugUI), "OnLogMessageReceived")]
internal static class DebugLogLimit
{
    private static void Postfix(List<ListUIItem_Generic> ___debugLogItems)
    {
        if (___debugLogItems.Count > 1000)
            ___debugLogItems.RemoveRange(0, ___debugLogItems.Count - 900);
    }
}
