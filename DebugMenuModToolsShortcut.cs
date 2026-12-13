using System;
using System.Reflection;
using HarmonyLib;

namespace SaltExtraDebug;

// Optional integration: do not reference the framework assembly or intercept
// Unity keyboard input (TMP still needs the typed letter). Only veto the Mods
// tab shortcut while a visible debug search field owns keyboard focus.
[HarmonyPatch]
internal static class DebugMenuModToolsShortcut
{
    private static bool Prepare() => TargetMethod() != null;

    private static MethodBase TargetMethod()
    {
        Type controller = AccessTools.TypeByName("Silverpine.ModdingTools.InventoryModsTabController");
        if (controller == null) return null;
        MethodInfo gate = AccessTools.DeclaredMethod(controller, "CanUseInventoryShortcut", Type.EmptyTypes);
        return gate != null && !gate.IsStatic && gate.ReturnType == typeof(bool) ? gate : null;
    }

    private static bool Prefix(ref bool __result)
    {
        if (!DebugMenuInput.IsSearchFocused()) return true;
        __result = false;
        return false;
    }
}
