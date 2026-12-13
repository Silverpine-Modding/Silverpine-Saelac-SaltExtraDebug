using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Serialization;
using BepInEx;
using HarmonyLib;
using SaltExtraDebug;

internal static class ModToolsShortcutChecks
{
    private static int checks, originalCalls;
    private static bool focused, originalAllowed;

    internal static int Run(string gameDirectory)
    {
        Assembly plugin = typeof(Plugin).Assembly;
        Type patch = plugin.GetType("SaltExtraDebug.DebugMenuModToolsShortcut", true);
        Type input = plugin.GetType("SaltExtraDebug.DebugMenuInput", true);
        MethodInfo focus = AccessTools.Method(input, "IsSearchFocused");
        Check(!plugin.GetReferencedAssemblies().Any(a => a.Name == "ModdingTools"),
            "Compatibility adds no hard assembly dependency.");
        var dependencies = typeof(Plugin).GetCustomAttributes<BepInDependency>().ToArray();
        Check(dependencies.Length == 2 && dependencies.All(d => d.Flags == BepInDependency.DependencyFlags.SoftDependency),
            "Current and legacy framework load-order hints are optional.");
        Check(dependencies.Any(d => d.DependencyGUID == "Saelac.Silverpine.ModdingTools"),
            "Current framework loads before optional patch discovery.");
        var harmony = new Harmony("saltextradebug.tests.modtools.shortcut");
        var absentTargets = harmony.CreateClassProcessor(patch).Patch();
        Check(absentTargets == null || absentTargets.Count == 0,
            "No framework installed: Harmony skips the optional target safely.");

        // Load the installed framework only after verifying the absent case.
        Assembly framework = Assembly.LoadFrom(Path.Combine(gameDirectory, "BepInEx/plugins/ModdingTools/ModdingTools.dll"));
        Type controller = framework.GetType("Silverpine.ModdingTools.InventoryModsTabController", true);
        MethodInfo gate = AccessTools.DeclaredMethod(controller, "CanUseInventoryShortcut", Type.EmptyTypes);
        var targets = harmony.CreateClassProcessor(patch).Patch();
        Check(targets.Count == 1 && Harmony.GetPatchInfo(gate).Prefixes.Any(p => p.owner == harmony.Id),
            "Real installed Mods-tab permission method is patched.");
        Check(PatchProcessor.GetOriginalInstructions(AccessTools.Method(controller, "Update"))
            .Any(i => i.Calls(gate)), "The installed M-key handler calls the guarded permission method.");
        Check(Harmony.GetPatchInfo(AccessTools.Method(controller, "Update")) == null,
            "Framework update/session lifecycle is not suppressed.");
        Check(PatchProcessor.GetOriginalInstructions(focus).Any(i => i.operand is MethodInfo method
                && method.Name == "get_isActiveAndEnabled")
            && PatchProcessor.GetOriginalInstructions(focus).Any(i => i.operand is MethodInfo method
                && method.Name == "get_IsSearchFocused"),
            "Focus gate requires both active debug UI and focused TMP search.");

        harmony.Patch(focus, prefix: new HarmonyMethod(typeof(ModToolsShortcutChecks), nameof(ReadFocus)));
        object instance = FormatterServices.GetUninitializedObject(controller);
        focused = true;
        Check(!(bool)gate.Invoke(instance, null),
            "Focused search vetoes the real installed shortcut before any Unity/game state is touched.");

        // Stand in for the permission method's Unity-dependent original body,
        // retaining the real Harmony prefix to verify pass-through and veto.
        harmony.Patch(gate, transpiler: new HarmonyMethod(typeof(ModToolsShortcutChecks), nameof(StubOriginal)));
        focused = false; originalAllowed = true;
        Check((bool)gate.Invoke(instance, null) && originalCalls == 1,
            "Unfocused: existing allowed shortcut still runs.");
        originalAllowed = false;
        Check(!(bool)gate.Invoke(instance, null) && originalCalls == 2,
            "Unfocused: existing shortcut restrictions remain respected.");
        focused = true; originalAllowed = true;
        Check(!(bool)gate.Invoke(instance, null) && originalCalls == 2,
            "Refocusing suppresses the shortcut without running its original checks.");
        focused = false;
        Check((bool)gate.Invoke(instance, null) && originalCalls == 3,
            "Leaving search restores shortcut eligibility immediately.");
        harmony.UnpatchSelf();
        Console.WriteLine($"ModTools shortcut: {checks} optional-integration/focus checks against the installed framework.");
        return checks;
    }

    private static bool ReadFocus(ref bool __result) { __result = focused; return false; }
    private static bool OriginalPermission() { originalCalls++; return originalAllowed; }
    private static IEnumerable<CodeInstruction> StubOriginal()
    {
        yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(ModToolsShortcutChecks), nameof(OriginalPermission)));
        yield return new CodeInstruction(OpCodes.Ret);
    }
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        checks++;
    }
}
