using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SaltExtraDebug;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
[BepInDependency("Saelac.Silverpine.ModdingTools", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("renegadex.silverpine.moddingtools", BepInDependency.DependencyFlags.SoftDependency)]
public class Plugin : BaseUnityPlugin
{
    public const string PluginGuid = "salt.silverpine.extradebug";
    public const string PluginName = "Salt Extra Debug";
    public const string PluginVersion = "0.29.0";

    internal static BepInEx.Logging.ManualLogSource Log;

    internal static ConfigEntry<bool> FreeBuildEnabled;
    internal static ConfigEntry<bool> GodModeEnabled;
    internal static ConfigEntry<bool> StatChangesLocked;
    internal static ConfigEntry<bool> NoGoldDecreaseEnabled;
    internal static ConfigEntry<bool> NoDurabilityDecreaseEnabled;
    internal static ConfigEntry<bool> InfiniteEnergyEnabled;
    internal static ConfigEntry<bool> BlockNegativeStatusEffects;
    internal static ConfigEntry<bool> AllowNpcTalkInCombat;
    internal static ConfigEntry<bool> ShowNpcPropertyBoundaries;
    private Harmony _harmony;

    private void Awake()
    {
        Log = Logger;
        CustomItemTypeResolution.Install();
        FreeBuildEnabled = Config.Bind(
            "Free Build",
            "Enabled",
            false,
            "Enables the Free Build gameplay patches."
        );
        GodModeEnabled = Config.Bind(
            "Cheats",
            "GodMode",
            false,
            "Prevents positive damage to the player while allowing healing."
        );
        StatChangesLocked = Config.Bind(
            "Cheats",
            "LockNegativeStatChanges",
            false,
            "Prevents hunger, thirst, sanity, and rest from getting worse."
        );
        NoGoldDecreaseEnabled = Config.Bind(
            "Cheats",
            "NoGoldDecrease",
            false,
            "Prevents the player's gold from decreasing while allowing gains."
        );
        NoDurabilityDecreaseEnabled = Config.Bind(
            "Cheats",
            "NoDurabilityDecrease",
            false,
            "Prevents item durability from decreasing while allowing repairs."
        );
        InfiniteEnergyEnabled = Config.Bind(
            "Cheats",
            "InfiniteEnergy",
            false,
            "Prevents the player's energy from decreasing while allowing recovery."
        );
        BlockNegativeStatusEffects = Config.Bind(
            "Cheats",
            "BlockNegativeStatusEffects",
            false,
            "Prevents harmful status effects from being applied to the player."
        );
        AllowNpcTalkInCombat = Config.Bind(
            "Cheats",
            "AllowNpcTalkInCombat",
            false,
            "Allows the player to start NPC dialogue while in combat."
        );
        ShowNpcPropertyBoundaries = Config.Bind(
            "Debug Overlays",
            "ShowNpcPropertyBoundaries",
            false,
            "Shows color-coded NPC property boundaries in the world."
        );

        _harmony = new Harmony(PluginGuid);
        _harmony.PatchAll();
        // Silverpine destroys the BepInEx startup host. Runtime components
        // belong to gameplay objects; static Harmony patches survive bootstrap.
    }
}

internal sealed class NpcPropertyBoundaryOverlay : MonoBehaviour
{
    private const float RefreshInterval = 0.5f;
    private const float LineWidth = 0.09f;
    private const float SharedOwnerInset = 0.12f;
    private const int OverlaySortingOrder = 32000;
    private const float LabelPixelHeight = 24f;

    private sealed class OwnerLabel
    {
        internal NPCName Owner;
        internal string Fallback;
        internal TextMeshPro Text;
        internal Vector3 Anchor;
        internal int SharedOwnerIndex;
        internal float MeshHeight;
    }

    private GameObject _root;
    private Material _lineMaterial;
    private readonly List<OwnerLabel> _labels = new();
    private float _refreshTimer;
    private float _lastLabelHeight = -1;
    private readonly List<(NPCName Owner, BoundsInt Bounds)> _footprints = new();

    internal void RefreshNow()
    {
        _refreshTimer = 0f;
    }

    private void LateUpdate()
    {
        if (_root == null || _labels.Count == 0) return;
        Camera camera = Camera.main;
        if (camera == null || !camera.orthographic || camera.pixelHeight <= 0)
        {
            return;
        }

        float height = DebugViewMath.WorldHeightForPixels(
            LabelPixelHeight, camera.orthographicSize, camera.pixelHeight);
        if (Mathf.Approximately(_lastLabelHeight, height)) return;
        _lastLabelHeight = height;
        foreach (OwnerLabel label in _labels)
        {
            if (label.Text == null)
            {
                continue;
            }
            label.Text.transform.localScale = Vector3.one * (height / label.MeshHeight);
            label.Text.transform.position = label.Anchor
                + Vector3.down * (label.SharedOwnerIndex * height * 1.3f);
        }
    }

    private void Update()
    {
        if (Plugin.ShowNpcPropertyBoundaries?.Value != true || Player.Instance == null
            || gameObject != Player.Instance.gameObject)
        {
            if (_root != null || _footprints.Count != 0) ClearOverlay();
            _refreshTimer = 0;
            return;
        }

        _refreshTimer -= Time.unscaledDeltaTime;
        if (_refreshTimer > 0f)
        {
            return;
        }

        _refreshTimer = RefreshInterval;
        if (_root == null || FootprintsChanged())
            RebuildOverlay(Plot.allPlots);
        else
            RefreshNames();
    }

    private void RebuildOverlay(IEnumerable<Plot> plots)
    {
        ClearOverlay();

        _root = new GameObject("SaltExtraDebug_NpcPropertyBoundaries");
        _root.hideFlags = HideFlags.DontSave;
        // The controller is on Player, but the geometry must stay in world
        // coordinates. Parenting labels to Player would move/scale the plots
        // whenever the player walks or a sprite-scaling mod changes their size.

        var ownerPlots = new Dictionary<NPCName, List<NpcPropertyGeometry.Rectangle>>();
        foreach (Plot plot in plots)
        {
            if (plot == null || plot.owners == null || plot.bounds.size.x <= 0 || plot.bounds.size.y <= 0)
            {
                continue;
            }

            foreach (NPCName owner in plot.owners)
            {
                if (owner == NPCName.None) continue;
                _footprints.Add((owner, plot.bounds));
                if (!ownerPlots.TryGetValue(owner, out var rectangles))
                {
                    rectangles = new List<NpcPropertyGeometry.Rectangle>();
                    ownerPlots.Add(owner, rectangles);
                }
                rectangles.Add(new NpcPropertyGeometry.Rectangle(
                    plot.bounds.xMin, plot.bounds.yMin, plot.bounds.xMax, plot.bounds.yMax));
            }
        }

        // Union each NPC's full footprint, even where exclusive and shared
        // plots meet. Matching anchors stack shared labels and inset outlines.
        var labelSlots = new Dictionary<NpcPropertyGeometry.Point, int>();
        foreach (var entry in ownerPlots.OrderBy(value => (int)value.Key))
        {
            NPCName owner = entry.Key;
            Color color = GetOwnerColor(owner);
            foreach (NpcPropertyGeometry.Region region in NpcPropertyGeometry.Build(entry.Value))
            {
                labelSlots.TryGetValue(region.LabelAnchor, out int index);
                labelSlots[region.LabelAnchor] = index + 1;
                foreach (NpcPropertyGeometry.Point[] contour in region.Contours)
                {
                    AddBoundary(contour, owner, color, index);
                }
                AddOwnerLabel(region.LabelAnchor, owner, color, index);
            }
        }
    }

    private void AddBoundary(
        NpcPropertyGeometry.Point[] contour,
        NPCName owner,
        Color color,
        int sharedOwnerIndex)
    {
        // Keep even a one-tile-wide neck open for shared-owner outlines.
        float inset = Mathf.Min(sharedOwnerIndex * SharedOwnerInset, 0.35f);
        const float z = -0.15f;

        var lineObject = new GameObject(
            "PropertyBoundary_" + owner,
            typeof(LineRenderer)
        );
        lineObject.hideFlags = HideFlags.DontSave;
        lineObject.transform.SetParent(_root.transform, false);

        LineRenderer line = lineObject.GetComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.loop = true;
        line.positionCount = contour.Length;
        line.startWidth = LineWidth;
        line.endWidth = LineWidth;
        line.startColor = color;
        line.endColor = color;
        line.numCapVertices = 2;
        line.numCornerVertices = 2;
        line.sortingLayerName = "Characters";
        line.sortingOrder = OverlaySortingOrder;

        Material material = GetLineMaterial();
        if (material != null)
        {
            line.sharedMaterial = material;
        }

        for (int i = 0; i < contour.Length; i++)
        {
            var point = NpcPropertyGeometry.InsetCorner(contour, i, inset);
            line.SetPosition(i, new Vector3(point.X - 0.5f, point.Y - 0.5f, z));
        }
    }

    private void AddOwnerLabel(
        NpcPropertyGeometry.Point anchor,
        NPCName owner,
        Color color,
        int sharedOwnerIndex)
    {
        var labelObject = new GameObject(
            "PropertyLabel_" + owner,
            typeof(TextMeshPro)
        );
        labelObject.hideFlags = HideFlags.DontSave;
        labelObject.transform.SetParent(_root.transform, false);
        labelObject.transform.position = new Vector3(
            anchor.X - 0.45f,
            anchor.Y - 0.35f,
            -0.16f
        );

        TextMeshPro label = labelObject.GetComponent<TextMeshPro>();
        string fallback = owner.ToString();
        label.richText = false;
        label.text = GetOwnerDisplayName(owner, fallback);
        label.fontSize = 36f;
        label.color = color;
        label.alignment = TextAlignmentOptions.TopLeft;
        label.enableWordWrapping = false;
        label.outlineColor = new Color(0f, 0f, 0f, 0.9f);
        label.outlineWidth = 0.18f;

        RectTransform rect = label.rectTransform;
        rect.pivot = new Vector2(0f, 1f);
        rect.sizeDelta = new Vector2(100f, 8f);
        label.ForceMeshUpdate();
        _labels.Add(new OwnerLabel
        {
            Owner = owner,
            Fallback = fallback,
            Text = label,
            Anchor = labelObject.transform.position,
            SharedOwnerIndex = sharedOwnerIndex,
            MeshHeight = Mathf.Max(0.1f, label.textBounds.size.y)
        });

        Renderer renderer = label.GetComponent<Renderer>();
        if (renderer != null)
        {
            renderer.sortingLayerName = "Characters";
            renderer.sortingOrder = OverlaySortingOrder + 1;
        }
    }

    private Material GetLineMaterial()
    {
        if (_lineMaterial != null)
        {
            return _lineMaterial;
        }

        Shader shader = Shader.Find("Sprites/Default")
            ?? Shader.Find("Hidden/Internal-Colored");
        if (shader == null)
        {
            return null;
        }

        _lineMaterial = new Material(shader)
        {
            name = "SaltExtraDebug_PropertyBoundaryMaterial",
            hideFlags = HideFlags.DontSave
        };
        return _lineMaterial;
    }

    private static Color GetOwnerColor(NPCName owner)
    {
        float hue = Mathf.Repeat(
            0.11f + (int)owner * 0.61803398875f,
            1f
        );
        Color color = Color.HSVToRGB(hue, 0.78f, 1f);
        color.a = 0.95f;
        return color;
    }

    private static string GetOwnerDisplayName(NPCName owner, string fallback)
    {
        if (NeuralNPC.neuralNPCs.TryGetValue(owner, out NeuralNPC npc)
            && npc != null)
        {
            return NpcTeleportDebug.DisplayName(npc, fallback);
        }
        return fallback;
    }

    // The game's plot list and owner lists have stable iteration order. Store
    // values (not live references) to catch in-place edits without sorting,
    // allocating arrays or trusting a potentially colliding hash each poll.
    private bool FootprintsChanged()
    {
        int index = 0;
        foreach (Plot plot in Plot.allPlots)
        {
            if (plot == null || plot.owners == null || plot.bounds.size.x <= 0 || plot.bounds.size.y <= 0)
                continue;
            foreach (NPCName owner in plot.owners)
            {
                if (owner == NPCName.None) continue;
                if (index >= _footprints.Count || _footprints[index].Owner != owner
                    || !_footprints[index].Bounds.Equals(plot.bounds))
                    return true;
                index++;
            }
        }
        return index != _footprints.Count;
    }

    private void RefreshNames()
    {
        foreach (OwnerLabel label in _labels)
        {
            if (label.Text == null) continue;
            string name = GetOwnerDisplayName(label.Owner, label.Fallback);
            if (label.Text.text == name) continue;
            label.Text.text = name;
            label.Text.ForceMeshUpdate();
            label.MeshHeight = Mathf.Max(0.1f, label.Text.textBounds.size.y);
            _lastLabelHeight = -1;
        }
    }

    private void ClearOverlay()
    {
        _labels.Clear();
        if (_root != null)
        {
            _root.SetActive(false);
            Destroy(_root);
            _root = null;
        }

        _footprints.Clear();
        _lastLabelHeight = -1;
    }

    private void OnDisable()
    {
        // Also runs when the player is replaced on save/scene load. No global
        // subscriptions or OnDestroy/unpatch callbacks depend on this object.
        ClearOverlay();
        if (_lineMaterial != null)
        {
            Destroy(_lineMaterial);
            _lineMaterial = null;
        }
        _refreshTimer = 0f;
    }
}

[HarmonyPatch]
internal static class DebugSpawnPrefabDeconstructablePatch
{
    private static MethodBase TargetMethod()
    {
        Type spawnAction = AccessTools.Inner(
            typeof(DebugUI),
            "DebugAction_SpawnPrefab"
        );

        MethodInfo target = spawnAction
            .GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
            .Prepend(spawnAction)
            .SelectMany(type => type.GetMethods(
                BindingFlags.Instance |
                BindingFlags.Static |
                BindingFlags.Public |
                BindingFlags.NonPublic
            ))
            .FirstOrDefault(method =>
            {
                ParameterInfo[] parameters = method.GetParameters();
                return method.ReturnType == typeof(void)
                    && parameters.Length == 2
                    && parameters[0].ParameterType == typeof(int)
                    && parameters[1].ParameterType == typeof(Vector2);
            });

        return target ?? throw new MissingMethodException(
            "Could not find the Debug Spawn Prefab placement callback."
        );
    }

    private static IEnumerable<CodeInstruction> Transpiler(
        IEnumerable<CodeInstruction> instructions)
    {
        MethodInfo markSpawned = AccessTools.Method(
            typeof(DebugSpawnPrefabDeconstructablePatch),
            nameof(MarkSpawned)
        );

        foreach (CodeInstruction instruction in instructions)
        {
            yield return instruction;

            if (instruction.opcode == OpCodes.Call
                && instruction.operand is MethodInfo method
                && method.Name == nameof(UnityEngine.Object.Instantiate)
                && method.ReturnType == typeof(GameObject))
            {
                yield return new CodeInstruction(
                    OpCodes.Call,
                    markSpawned
                );
            }
        }
    }

    private static GameObject MarkSpawned(GameObject spawned)
    {
        if (spawned == null)
        {
            return spawned;
        }

        Deconstructable deconstructable =
            spawned.GetComponent<Deconstructable>();

        if (deconstructable == null)
        {
            deconstructable = spawned.AddComponent<Deconstructable>();
            Traverse.Create(deconstructable)
                .Field("interactable")
                .SetValue(true);
            Traverse.Create(deconstructable)
                .Field("toDrop")
                .SetValue(new List<ItemNameAmountPair>());
        }

        deconstructable.playerPropertyOnly = false;
        return spawned;
    }
}

[HarmonyPatch(
    typeof(NeuralNPC),
    nameof(NeuralNPC.OnInteractInnerInvoke))]
internal static class AllowNpcTalkInCombatPatch
{
    [HarmonyPriority(Priority.First + 100)]
    private static void Prefix(out Player __state)
    {
        __state = null;
        if (Plugin.AllowNpcTalkInCombat.Value
            && Player.Instance != null
            && Player.Instance.inCombat)
        {
            __state = Player.Instance;
            __state.inCombat = false;
        }
    }

    private static void Finalizer(Player __state)
    {
        // Restore exactly the player we modified, including on exceptions.
        if (__state != null) __state.inCombat = true;
    }
}

[HarmonyPatch(typeof(PlayerAbility_Deconstruct), "OnUse")]
internal static class FreeBuildDeconstructPatch
{
    private static bool Prefix()
    {
        if (!Plugin.FreeBuildEnabled.Value)
        {
            return true;
        }

        PauseMenuManager.Instance.Close();

        Predicate<GameObject> canDeconstruct =
            gameObject => gameObject != null && gameObject.TryGetComponent<Deconstructable>(out _);

        Targetable.StartTargetingMode(
            gameObject =>
                gameObject.transform.GetVector2IntPosition().IsAdjacent3x3(
                    Player.Instance.transform.GetVector2IntPosition()
                )
                && canDeconstruct(gameObject),
            delegate(Targetable target)
            {
                if (target == null)
                {
                    UpperNotificationUI.Instance.OneOff(
                        "There's nothing to deconstruct here."
                    );
                    return;
                }

                var objects = Turfs.GetTurfGameObjects(target.transform.GetVector2IntPosition());
                List<GameObject> choices = objects
                    .Where(gameObject => canDeconstruct(gameObject))
                    .ToList();

                if (choices.Count == 0)
                {
                    UpperNotificationUI.Instance.OneOff(
                        "There's nothing to deconstruct here."
                    );
                }
                else if (choices.Count > 1)
                {
                    RadialMenuUI.Instance.OpenAndDraw(
                        choices.Select(gameObject =>
                            new ListUIItem_Generic(
                                (gameObject.GetComponent<INPCVisibleObject>()?.GetSimplified()
                                    ?? gameObject.name).ToUpperWords(),
                                ListUIItem_Generic.GameObjectToIcon(gameObject),
                                "",
                                delegate
                                {
                                    if (gameObject != null && gameObject.TryGetComponent<Deconstructable>(out var choice))
                                        choice.Deconstruct(true);
                                }
                            )
                        ).ToList()
                    );
                }
                else
                {
                    choices[0]
                        .GetComponent<Deconstructable>()
                        .Deconstruct(true);
                }
            },
            autoSelectSolitary: true
        );

        return false;
    }
}

// Restrict the substitutions to the game's player-facing interaction methods.
// No stack walks, global inventory hooks, or ambient flags for nested callbacks.
[HarmonyPatch]
internal static class FreeBuildHarvesting
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (Type type in new[] { typeof(Tree), typeof(Grass), typeof(ResourceNode),
            typeof(QuarryResourceNode), typeof(ResinWall), typeof(Deconstructable) })
            yield return AccessTools.DeclaredMethod(type, "OnInteract", new[] { typeof(GameObject) });

        // The placement closure uses a fixed ten turns for sites, even if
        // workMinutes is zero. Patch only the closure calling StartLongInteraction.
        Type item = AccessTools.Inner(typeof(PlayerAbility_Construct), "ConstructionItem");
        MethodInfo start = AccessTools.Method(typeof(Player), nameof(Player.StartLongInteraction));
        foreach (Type type in item.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).Prepend(item))
            foreach (MethodInfo method in AccessTools.GetDeclaredMethods(type))
                if (method.Name.Contains("StartPlacementMode") && method.ReturnType == typeof(void)
                    && method.GetParameters().Length == 2
                    && PatchProcessor.GetOriginalInstructions(method).Any(i => i.Calls(start)))
                    yield return method;
    }

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        MethodInfo single = AccessTools.Method(typeof(Inventory), nameof(Inventory.GetItemWithPredicate));
        MethodInfo list = AccessTools.Method(typeof(Inventory), nameof(Inventory.GetItemsWithPredicate));
        MethodInfo interaction = AccessTools.Method(typeof(Player), nameof(Player.StartLongInteraction));
        foreach (CodeInstruction instruction in instructions)
        {
            string replacement = instruction.Calls(single) ? nameof(FindTool)
                : instruction.Calls(list) ? nameof(FindTools)
                : instruction.Calls(interaction) ? nameof(Interact) : null;
            if (replacement == null) yield return instruction;
            else yield return new CodeInstruction(instruction)
            {
                opcode = OpCodes.Call,
                operand = AccessTools.Method(typeof(FreeBuildHarvesting), replacement)
            };
        }
    }

    private static Item FindTool(Inventory inventory, Predicate<Item> predicate) =>
        inventory.GetItemWithPredicate(predicate) ?? MakeVirtualTool(inventory, predicate);

    private static List<Item> FindTools(Inventory inventory, Predicate<Item> predicate)
    {
        List<Item> items = inventory.GetItemsWithPredicate(predicate);
        if (items.Count == 0 && MakeVirtualTool(inventory, predicate) is Item tool)
            items.Add(tool);
        return items;
    }

    private static Item MakeVirtualTool(Inventory inventory, Predicate<Item> predicate)
    {
        if (Plugin.FreeBuildEnabled?.Value != true || Player.Instance == null
            || Player.Instance.worldInventory == null || inventory != Player.Instance.worldInventory.inventory)
            return null;

        Item template = ItemLibrary.Items.Find(predicate);
        if (template == null) return null;
        // Clone the actual match, not a second name lookup (modded names can collide).
        Item tool = template.DeepClone();
        if (tool.TryGetItemComponent<ItemComponent_HarvestingTool>(out var harvestingTool))
            harvestingTool.Quality = Quality.Legendary;
        if (tool.TryGetItemComponent<ItemComponent_Durability>(out var durability))
        {
            durability.maxDurability = 1000000f;
            durability.Durability = durability.maxDurability;
        }
        return tool;
    }

    private static void Interact(Player player, Action success, int turns, Action failure, Action cleanup)
    {
        if (Plugin.FreeBuildEnabled?.Value != true || player != Player.Instance)
        {
            player.StartLongInteraction(success, turns, failure, cleanup);
            return;
        }
        try { success?.Invoke(); }
        finally { cleanup?.Invoke(); }
    }
}

[HarmonyPatch(
    typeof(StatusEffectsTarget),
    nameof(StatusEffectsTarget.AddStatusEffect))]
internal static class BlockNegativeStatusEffectsPatch
{
    private static readonly HashSet<Type> HarmfulEffects = new()
    {
        typeof(StatusEffect_Burning),
        typeof(StatusEffect_Cold),
        typeof(StatusEffect_Confused),
        typeof(StatusEffect_Encumbered),
        typeof(StatusEffect_FrostPoison),
        typeof(StatusEffect_Hungry),
        typeof(StatusEffect_Insane),
        typeof(StatusEffect_Poison),
        typeof(StatusEffect_Slowed),
        typeof(StatusEffect_Soaked),
        typeof(StatusEffect_Stunned),
        typeof(StatusEffect_Thirsty),
        typeof(StatusEffect_Tired)
    };

    private static bool Prefix(
        StatusEffectsTarget __instance,
        StatusEffect newStatusEffect)
    {
        if (!Plugin.BlockNegativeStatusEffects.Value
            || Player.Instance == null
            || __instance != Player.Instance.statusEffectsTarget
            || newStatusEffect == null)
        {
            return true;
        }

        return !HarmfulEffects.Contains(newStatusEffect.GetType());
    }
}

[HarmonyPatch(
    typeof(Player.PlayerResource),
    nameof(Player.PlayerResource.Value),
    MethodType.Setter)]
internal static class InfiniteEnergyPatch
{
    private static void Prefix(Player.PlayerResource __instance, ref int value)
    {
        if (Plugin.InfiniteEnergyEnabled.Value
            && Player.Instance != null
            && __instance == Player.Instance.energy
            && value < __instance.Value)
        {
            value = __instance.Value;
        }
    }
}

[HarmonyPatch(
    typeof(ItemComponent_Durability),
    nameof(ItemComponent_Durability.Durability),
    MethodType.Setter)]
internal static class NoDurabilityDecreasePatch
{
    private static void Prefix(
        ItemComponent_Durability __instance,
        ref float value)
    {
        if (Plugin.NoDurabilityDecreaseEnabled.Value
            && value < __instance.Durability)
        {
            value = __instance.Durability;
        }
    }
}

[HarmonyPatch]
internal static class NoGoldDecreasePatch
{
    private static readonly FieldInfo GoldField = AccessTools.Field(
        typeof(Inventory),
        nameof(Inventory.gold)
    );

    private static IEnumerable<MethodBase> TargetMethods()
    {
        int goldToken = GoldField.MetadataToken;

        foreach (Type type in typeof(Inventory).Assembly.GetTypes())
        {
            MethodInfo[] methods;
            try
            {
                methods = type.GetMethods(
                    BindingFlags.Instance |
                    BindingFlags.Static |
                    BindingFlags.Public |
                    BindingFlags.NonPublic |
                    BindingFlags.DeclaredOnly
                );
            }
            catch
            {
                continue;
            }

            foreach (MethodInfo method in methods)
            {
                // Loading a save must restore its actual balance, not a previous
                // session's larger balance if the inventory object is reused.
                if (type == typeof(Inventory) && method.Name == nameof(Inventory.Deserialize))
                    continue;
                if (ContainsGoldStore(method, goldToken))
                {
                    yield return method;
                }
            }
        }
    }

    private static bool ContainsGoldStore(MethodInfo method, int goldToken)
    {
        try
        {
            byte[] il = method.GetMethodBody()?.GetILAsByteArray();
            if (il == null || il.Length < 5)
            {
                return false;
            }

            byte token0 = (byte)goldToken;
            byte token1 = (byte)(goldToken >> 8);
            byte token2 = (byte)(goldToken >> 16);
            byte token3 = (byte)(goldToken >> 24);

            for (int i = 0; i <= il.Length - 5; i++)
            {
                // 0x7D is the single-byte IL opcode for stfld.
                if (il[i] == 0x7D
                    && il[i + 1] == token0
                    && il[i + 2] == token1
                    && il[i + 3] == token2
                    && il[i + 4] == token3)
                {
                    return true;
                }
            }
        }
        catch
        {
            // Some runtime-generated methods do not expose a readable body.
        }

        return false;
    }

    private static IEnumerable<CodeInstruction> Transpiler(
        IEnumerable<CodeInstruction> instructions)
    {
        MethodInfo guardedStore = AccessTools.Method(
            typeof(NoGoldDecreasePatch),
            nameof(SetGold)
        );

        foreach (CodeInstruction instruction in instructions)
        {
            if (instruction.opcode == OpCodes.Stfld
                && instruction.operand is FieldInfo field
                && field == GoldField)
            {
                var replacement = new CodeInstruction(
                    OpCodes.Call,
                    guardedStore
                );
                replacement.labels.AddRange(instruction.labels);
                replacement.blocks.AddRange(instruction.blocks);
                yield return replacement;
            }
            else
            {
                yield return instruction;
            }
        }
    }

    private static void SetGold(Inventory inventory, int newValue)
    {
        if (Plugin.NoGoldDecreaseEnabled.Value
            && newValue < inventory.gold
            && Player.Instance != null
            && Player.Instance.worldInventory != null
            && Player.Instance.worldInventory.inventory == inventory)
        {
            return;
        }

        inventory.gold = newValue;
    }
}

[HarmonyPatch]
internal static class GodModePatch
{
    private static MethodBase TargetMethod()
    {
        return AccessTools.Method(typeof(Damagable), "AnimateDamage");
    }

    private static bool Prefix(
        Damagable __instance,
        Damage damage,
        ref System.Collections.IEnumerator __result)
    {
        if (!Plugin.GodModeEnabled.Value
            || Player.Instance == null
            || __instance != Player.Instance.damagable
            || damage.amount <= 0)
        {
            return true;
        }

        __result = NoDamage();
        return false;
    }

    private static System.Collections.IEnumerator NoDamage()
    {
        yield break;
    }
}

[HarmonyPatch(
    typeof(Player.PlayerResource),
    nameof(Player.PlayerResource.Value),
    MethodType.Setter)]
internal static class StatChangesSetterPatch
{
    private static void Prefix(
        Player.PlayerResource __instance,
        ref int value)
    {
        if (!Plugin.StatChangesLocked.Value || Player.Instance == null)
        {
            return;
        }

        int current = __instance.Value;

        if ((__instance == Player.Instance.hunger
                || __instance == Player.Instance.thirst)
            && value > current)
        {
            value = current;
        }

        if ((__instance == Player.Instance.sanity
                || __instance == Player.Instance.rest)
            && value < current)
        {
            value = current;
        }
    }
}

[HarmonyPatch(
    typeof(Player.PlayerResource),
    nameof(Player.PlayerResource.ChangeQuiet))]
internal static class StatChangesQuietPatch
{
    private static void Prefix(
        Player.PlayerResource __instance,
        ref int change)
    {
        // ChangeQuiet writes the backing field directly, bypassing Value.
        if (change < 0 && Plugin.InfiniteEnergyEnabled.Value && Player.Instance != null
            && __instance == Player.Instance.energy)
        {
            change = 0;
            return;
        }
        if (!Plugin.StatChangesLocked.Value || Player.Instance == null)
        {
            return;
        }

        if ((__instance == Player.Instance.hunger
                || __instance == Player.Instance.thirst)
            && change > 0)
        {
            change = 0;
        }

        if ((__instance == Player.Instance.sanity
                || __instance == Player.Instance.rest)
            && change < 0)
        {
            change = 0;
        }
    }
}

[HarmonyPatch(typeof(ConstructionSite), nameof(ConstructionSite.OnInteract))]
internal static class ConstructionSiteHammerPatch
{
    private static bool Prefix(ConstructionSite __instance)
    {
        if (!Plugin.FreeBuildEnabled.Value)
        {
            return true;
        }

        List<ItemNameAmountPair> requiredItems = __instance.requiredItems;
        if (requiredItems == null || string.IsNullOrEmpty(__instance.prefabName))
        {
            UpperNotificationUI.Instance.OneOff("This construction site has no building plan.");
            return false;
        }

        if (requiredItems.Count > 0)
        {
            Inventory siteInventory = Traverse.Create(__instance).Field("inventory").GetValue<Inventory>();
            DialogBox.Instance.DisplayTextNoDialog(
                "Missing materials: " +
                string.Join(", ", requiredItems.Select(
                    i => $"<b>{i.itemName}</b> x <color=yellow>{i.amount}</color>"
                )),
                new DialogOption("Deposit Materials", delegate
                {
                    foreach (ItemNameAmountPair requiredItem in requiredItems)
                    {
                        int amount = requiredItem.amount;
                        for (int i = 0; i < amount; i++)
                        {
                            Item item = Player.Instance.worldInventory.inventory
                                .GetItemByName(requiredItem.itemName);
                            if (item == null)
                            {
                                break;
                            }

                            requiredItem.amount--;
                            item.RemoveItemFromInventory();
                            siteInventory.TryAddItem(item);
                        }
                    }

                    requiredItems.RemoveAll(item => item.amount == 0);
                }),
                new DialogOption("Leave", null)
            );
        }
        else
        {
            // A zero-turn status still queues an interaction. Finish directly;
            // the game handles construction, sounds and destruction here.
            __instance.FinishConstruction(null);
        }

        // Keep existing sites' material requirements and native deposit flow.
        return false;
    }
}

[HarmonyPatch]
internal static class StartPlacementModePatch
{
    private static MethodBase TargetMethod()
    {
        var constructionItemType = AccessTools.Inner(
            typeof(PlayerAbility_Construct),
            "ConstructionItem"
        );

        return AccessTools.Method(
            constructionItemType,
            "StartPlacementMode"
        );
    }

    private static void Prefix(object __instance)
    {
        if (!Plugin.FreeBuildEnabled.Value)
        {
            return;
        }

        Traverse.Create(__instance)
            .Field("playerPropertyOnly")
            .SetValue(false);
        Traverse.Create(__instance)
            .Field("requiresHammer")
            .SetValue(false);
        Traverse.Create(__instance)
            .Field("requiredItems")
            .SetValue(new List<ItemNameAmountPair>());
        Traverse.Create(__instance)
            .Field("workMinutes")
            .SetValue(0);
    }

}

[HarmonyPatch]
internal static class PlacementZoneNamePatch
{
    private static MethodBase TargetMethod()
    {
        Type constructionItemType = AccessTools.Inner(
            typeof(PlayerAbility_Construct),
            "ConstructionItem"
        );

        IEnumerable<Type> types =
            new[] { constructionItemType }
                .Concat(constructionItemType.GetNestedTypes(
                    BindingFlags.Public | BindingFlags.NonPublic
                ));

        MethodInfo target = types
            .SelectMany(type => type.GetMethods(
                BindingFlags.Instance |
                BindingFlags.Static |
                BindingFlags.Public |
                BindingFlags.NonPublic
            ))
            .FirstOrDefault(method =>
            {
                ParameterInfo[] parameters = method.GetParameters();

                return method.Name.Contains("StartPlacementMode")
                    && method.ReturnType == typeof(bool)
                    && parameters.Length == 2
                    && parameters[0].ParameterType == typeof(Vector2)
                    && parameters[1].ParameterType == typeof(bool);
            });

        if (target == null)
        {
            throw new MissingMethodException(
                "Could not find the StartPlacementMode placement-validation function."
            );
        }

        return target;
    }

    private static IEnumerable<CodeInstruction> Transpiler(
        IEnumerable<CodeInstruction> instructions)
    {
        MethodInfo getPositionZoneName = AccessTools.Method(
            typeof(MapZone),
            nameof(MapZone.GetPositionZoneName),
            new[] { typeof(Vector2Int) }
        );

        MethodInfo modifyZoneName = AccessTools.Method(
            typeof(PlacementZoneNamePatch),
            nameof(ModifyZoneName)
        );

        foreach (CodeInstruction instruction in instructions)
        {
            yield return instruction;

            if (instruction.Calls(getPositionZoneName))
            {
                yield return new CodeInstruction(
                    OpCodes.Call,
                    modifyZoneName
                );
            }
        }

    }

    private static string ModifyZoneName(string originalZoneName)
    {
        if (!Plugin.FreeBuildEnabled.Value)
        {
            return originalZoneName;
        }

        string modifiedZoneName = "Outside";

        return modifiedZoneName;
    }
}

[HarmonyPatch(typeof(DebugUI), nameof(DebugUI.ShowDebugOptions))]
internal static class AddCheatButtonsPatch
{
    private static void Postfix()
    {
        NpcPropertyOverlayLifecycle.EnsureForPlayer(Player.Instance);

        if (GenericListUI.Instance == null)
        {
            return;
        }

        GameObject contentRoot = Traverse.Create(GenericListUI.Instance)
            .Field("instanceRoot")
            .GetValue<GameObject>();

        if (contentRoot == null)
        {
            return;
        }

        AddToggle(contentRoot, "Free Build", Plugin.FreeBuildEnabled);
        AddToggle(contentRoot, "God Mode", Plugin.GodModeEnabled);
        AddToggle(contentRoot, "Toggle Stat Changes", Plugin.StatChangesLocked);
        AddToggle(contentRoot, "NoGoldDecrease", Plugin.NoGoldDecreaseEnabled);
        AddToggle(
            contentRoot,
            "NoDurabilityDecrease",
            Plugin.NoDurabilityDecreaseEnabled
        );
        AddToggle(
            contentRoot,
            "Infinite Energy",
            Plugin.InfiniteEnergyEnabled
        );
        AddToggle(
            contentRoot,
            "Block Negative Status Effects",
            Plugin.BlockNegativeStatusEffects
        );
        AddToggle(
            contentRoot,
            "Allow NPC Talk In Combat",
            Plugin.AllowNpcTalkInCombat
        );
        AddToggle(
            contentRoot,
            "Show NPC Property Boundaries",
            Plugin.ShowNpcPropertyBoundaries
        );
        AddAction(
            contentRoot,
            "View Whole World Tile",
            WorldTileOverview.Toggle,
            WorldTileOverview.IsActive
                ? "<color=#70e070>ON</color>"
                : "<color=#e07070>OFF</color>"
        );
        AddAction(
            contentRoot,
            "Force NPC Daily Reset",
            ForceNpcDailyReset
        );
        AddAction(
            contentRoot,
            "Duplicate Inventory Item",
            StartDuplicateInventoryItem
        );
        AddAction(
            contentRoot,
            "Teleport NPC To Player",
            NpcTeleportDebug.ShowPicker
        );
        AddCloseButton(contentRoot);
    }

    private static void AddToggle(
        GameObject contentRoot,
        string name,
        ConfigEntry<bool> setting)
    {
        var item = new ListUIItem_Generic(
            name,
            null,
            setting.Value
                ? "<color=#70e070>ON</color>"
                : "<color=#e07070>OFF</color>",
            delegate
            {
                setting.Value = !setting.Value;
                if (!setting.ConfigFile.SaveOnConfigSet) setting.ConfigFile.Save();
                GenericListUI.Instance.Close();
                DebugUI.Instance.ShowDebugOptions();
            });

        GameObject row = UnityEngine.Object.Instantiate(
            Resources.Load<GameObject>(
                "MiscPrefabs/ListUI/" + item.PrefabName
            ),
            contentRoot.transform,
            false
        );

        item.instantiated = row;
        item.HandleInstantiated(row);
    }

    private static void AddAction(
        GameObject contentRoot,
        string name,
        Action callback,
        string suffix = "")
    {
        var item = new ListUIItem_Generic(
            name,
            null,
            suffix,
            delegate
            {
                GenericListUI.Instance.Close();
                callback();
            }
        );

        GameObject row = UnityEngine.Object.Instantiate(
            Resources.Load<GameObject>(
                "MiscPrefabs/ListUI/" + item.PrefabName
            ),
            contentRoot.transform,
            false
        );

        item.instantiated = row;
        item.HandleInstantiated(row);
    }

    private static void ForceNpcDailyReset()
    {
        foreach (NeuralNPC npc in NeuralNPC.neuralNPCs.Values.ToArray())
        {
            if (npc != null)
            {
                // NeuralNPC.OnNewDay does not use its integer argument.
                npc.OnNewDay(0);
            }
        }
    }

    private static void StartDuplicateInventoryItem()
    {
        if (Player.Instance == null
            || Player.Instance.worldInventory == null
            || InventoryUI.Instance == null)
        {
            return;
        }

        Inventory inventory = Player.Instance.worldInventory.inventory;
        if (inventory == null || inventory.GetItemCount() == 0)
        {
            UpperNotificationUI.Instance.OneOff(
                "There are no inventory items to duplicate."
            );
            return;
        }

        InventoryUI.Instance.StartSelectionMode(
            item => item != null,
            delegate(Item selectedItem)
            {
                if (selectedItem == null || Player.Instance == null || Player.Instance.worldInventory == null
                    || inventory != Player.Instance.worldInventory.inventory || !inventory.ContainsItem(selectedItem))
                {
                    return;
                }

                Item duplicate = selectedItem.DeepClone();
                bool originalAllowEncumbered = inventory.allowEncumbered;
                int originalMaxItems = inventory.maxItems;

                try
                {
                    // A debug duplication action should not silently fail just
                    // because the inventory is already at its normal limit.
                    inventory.allowEncumbered = true;
                    inventory.maxItems = int.MaxValue;

                    if (!inventory.TryAddItem(duplicate))
                    {
                        UpperNotificationUI.Instance.OneOff(
                            "Could not duplicate "
                            + selectedItem.GetFinalName() + "."
                        );
                        return;
                    }
                }
                finally
                {
                    inventory.allowEncumbered = originalAllowEncumbered;
                    inventory.maxItems = originalMaxItems;
                    inventory.UpdateEncumbered();
                }

                AnimationHelper.Instance.SpawnItemFloatingText(
                    duplicate,
                    Player.Instance.transform
                );
                UpperNotificationUI.Instance.OneOff(
                    "Duplicated " + duplicate.GetFinalName() + "."
                );
            }
        );
    }

    internal static void AddCloseButton(GameObject contentRoot)
    {
        contentRoot.GetComponentInParent<DebugMenuPages>(true)?.RefreshCloseButton();
    }
}

[HarmonyPatch(typeof(DebugUI), "Awake")]
internal static class DebugUIAwakePatch
{
    private static bool Prefix(DebugUI __instance)
    {
        DebugUI.Instance = __instance;

        foreach (Transform child in __instance.transform)
        {
            child.gameObject.SetActive(false);
        }

        // Returning false prevents the original Awake from disabling DebugUI.
        return false;
    }

}

[HarmonyPatch(typeof(DialogBox), "DrawUpperButtons")]
internal static class DialogBoxDrawUpperButtonsPatch
{
    private static IEnumerable<CodeInstruction> Transpiler(
        IEnumerable<CodeInstruction> instructions)
    {
        MethodInfo debugBuildGetter = AccessTools.PropertyGetter(
            typeof(Debug),
            nameof(Debug.isDebugBuild)
        );

        foreach (CodeInstruction instruction in instructions)
        {
            if (instruction.Calls(debugBuildGetter))
            {
                // Replace Debug.isDebugBuild with the constant true.
                var replacement = new CodeInstruction(OpCodes.Ldc_I4_1);
                replacement.labels.AddRange(instruction.labels);
                replacement.blocks.AddRange(instruction.blocks);

                yield return replacement;
            }
            else
            {
                yield return instruction;
            }
        }

    }
}
