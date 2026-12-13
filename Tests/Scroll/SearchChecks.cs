using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using SaltExtraDebug;
using TMPro;

internal static class SearchChecks
{
    private static int checks;
    internal static int Run()
    {
        string[] names = { "Max Gold", "NoGoldDecrease OFF", "Free Build <color=#70e070>ON</color>",
            "Teleport NPC To Player", "Acacia", "Octavia", "<b>Ancient</b> Iron Sword", "Function<T>", "Line<br>Break" };
        string[] labels = names.Select(DebugMenuSearch.PlainText).ToArray();
        Match(labels, "", Enumerable.Range(0, names.Length).ToArray(), "Empty query shows every entry.");
        Match(labels, null, Enumerable.Range(0, names.Length).ToArray(), "Null query is empty.");
        Match(labels, "  \t \n", Enumerable.Range(0, names.Length).ToArray(), "Whitespace query is empty.");
        Match(labels, "gOlD", new[] { 0, 1 }, "Case-insensitive substrings find separate functions.");
        Match(labels, "gold off", new[] { 1 }, "Name and suffix can both be searched.");
        Match(labels, "build on", new[] { 2 }, "Rich-text suffix is searchable as visible text.");
        Match(labels, "70e070", Array.Empty<int>(), "Formatting metadata does not produce false matches.");
        Match(labels, "on free", new[] { 2 }, "All words match in any order.");
        Match(labels, "   NPC\tplayer  ", new[] { 3 }, "Whitespace between terms is ignored.");
        Match(labels, "cacia", new[] { 4 }, "Partial NPC name matches.");
        Match(labels, "iron ancient", new[] { 6 }, "Multiple item-name words match.");
        Match(labels, "function<t>", new[] { 7 }, "Non-markup angle brackets remain searchable.");
        Match(labels, "line break", new[] { 8 }, "Line-break markup preserves word separation.");
        Match(labels, ".*", Array.Empty<int>(), "Queries are literal, not regular expressions.");
        Match(labels, "no such entry", Array.Empty<int>(), "No-results queries are empty.");
        Match(new string[] { null, "" }, "gold", Array.Empty<int>(), "Null/empty labels are safe.");
        Match(Array.Empty<string>(), "gold", Array.Empty<int>(), "Empty menus are safe.");
        Check(DebugMenuSearch.PlainText("<color=red>A</color><i>bc</i>") == "Abc", "Inline formatting does not split names.");
        Check(DebugMenuSearch.PlainText(null) == "", "Missing text normalizes safely.");

        string[] large = Enumerable.Range(0, 200).Select(i => "NPC " + i).ToArray();
        Match(large, "199", new[] { 199 }, "Search includes entries beyond the visible page.");
        int[] matches = DebugMenuSearch.FindMatches(large, "1");
        var layout = DebugMenuPageLayout.Build(900, 200, matches.Select(_ => 300f).ToArray(), (_, __) => 50);
        Check(layout.PageStarts.Count > 1, "Large search results are paginated.");
        Check(layout.Cells.Select(cell => matches[cell.Item]).SequenceEqual(matches), "Every filtered cell maps to its original row in order.");
        int invoked = -1;
        Action[] actions = Enumerable.Range(0, 200).Select(i => (Action)(() => invoked = i)).ToArray();
        int selected = layout.Cells.Last().Item;
        actions[matches[selected]]();
        Check(invoked == matches.Last(), "Filtered selection invokes the original item's callback.");
        Check(DebugMenuSearch.FindMatches(large, "no match").Length == 0
            && DebugMenuSearch.FindMatches(large, "").Length == 200, "Clearing no-results restores the entire list.");
        CheckState();
        CheckInputAndWiring();
        Console.WriteLine($"Search: {checks} filtering/state/native-wiring checks (typing/rendering still needs in-game verification).");
        return checks;
    }

    private static void CheckState()
    {
        var state = new DebugMenuPageState();
        state.Begin("main"); state.Save(30);
        Check(state.Query == "", "New screens start unfiltered.");
        Check(state.SetQuery("gold") && state.FirstItem == 0, "New search starts on its first results page.");
        state.Save(12);
        Check(!state.SetQuery("gold") && state.FirstItem == 12, "Unchanged search does not reset result paging.");
        state.Begin("main");
        Check(state.Query == "gold" && state.FirstItem == 12, "Toggle redraw and reopen preserve search and results page.");
        state.Begin("teleport");
        Check(state.Query == "" && state.FirstItem == 0, "Submenu never inherits the main-menu search.");
        state.Save(40); state.SetQuery("Acacia");
        state.Begin("spectate"); state.SetQuery("Octavia");
        state.Begin("main");
        Check(state.Query == "gold" && state.FirstItem == 12, "Main menu query and result page stay independent.");
        Check(state.SetQuery("g") && state.FirstItem == 0, "Changed query resets result paging.");
        state.Save(5); state.SetQuery("");
        Check(state.FirstItem == 30 && state.Query == "", "Clear restores the original unfiltered page.");
        state.Begin("teleport");
        Check(state.Query == "Acacia", "NPC picker remembers its own query.");
        state.SetQuery(null);
        Check(state.FirstItem == 40, "Clearing another screen restores its own position.");
        state.Begin("spectate");
        Check(state.Query == "Octavia", "Other submenu remains unaffected.");
        state.Begin(null);
        Check(!state.SetQuery("unrelated") && state.Query == "", "Non-debug screens cannot mutate searches.");
        state.Begin("spectate");
        Check(state.Query == "Octavia", "Unrelated list leaves search memory intact.");
        state.SetQuery(" ");
        Check(state.Query == "", "Whitespace-only input clears filtering.");
        state.Begin("custom-item:quality");
        Check(state.Query == "", "Wizard screens have their own search state.");
        var replacement = new DebugMenuPageState(); replacement.Begin("main");
        Check(replacement.Query == "" && replacement.FirstItem == 0, "Replacement UI starts a fresh session.");
    }

    private static void CheckInputAndWiring()
    {
        Check(!DebugMenuSearch.AllowCloseKey(true, false), "Typing a configured letter close-key doesn't close search.");
        Check(DebugMenuSearch.AllowCloseKey(true, true), "Escape still dismisses focused search/menu.");
        Check(DebugMenuSearch.AllowCloseKey(false, false), "Configured close key still works outside the input.");
        Type pages = typeof(Plugin).Assembly.GetType("SaltExtraDebug.DebugMenuPages", true);
        var create = PatchProcessor.GetOriginalInstructions(AccessTools.Method(pages, "CreateSearchBar"));
        Check(create.Any(i => i.Calls(AccessTools.PropertySetter(typeof(TMP_InputField), "textComponent")))
            && create.Any(i => i.Calls(AccessTools.PropertySetter(typeof(TMP_InputField), "textViewport"))),
            "Search input has native TMP text and viewport wiring.");
        Check(!create.Any(i => i.operand is MethodInfo method && method.Name == "Instantiate"),
            "Search does not clone another UI's submission callbacks.");
        var begin = PatchProcessor.GetOriginalInstructions(AccessTools.Method(pages, "Begin"));
        Check(begin.Any(i => i.Calls(AccessTools.Method(typeof(TMP_InputField), "SetTextWithoutNotify"))),
            "Changing menus restores query without triggering a filter reset.");
        Check(begin.Any(i => i.Calls(AccessTools.Method(typeof(TMP_InputField), "DeactivateInputField"))),
            "Screen changes release the old field's focus.");
        Type runtimeSearch = typeof(Plugin).Assembly.GetType("SaltExtraDebug.DebugMenuSearch", true);
        Check(PatchProcessor.GetOriginalInstructions(AccessTools.Method(pages, "Reflow"))
            .Any(i => i.Calls(AccessTools.Method(runtimeSearch, "FindMatches"))), "Filtering happens before runtime pagination.");
        Check(PatchProcessor.GetOriginalInstructions(AccessTools.Method(pages, "ClearSearch"))
            .Any(i => i.Calls(AccessTools.Method(typeof(TMP_InputField), "ActivateInputField"))), "Clear returns focus to search.");
    }

    private static void Match(string[] labels, string query, int[] expected, string message) =>
        Check(DebugMenuSearch.FindMatches(labels, query).SequenceEqual(expected), message);
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        checks++;
    }
}
