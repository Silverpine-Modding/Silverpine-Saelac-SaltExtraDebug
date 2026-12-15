using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SaltExtraDebug;

// Uses native row objects/callbacks. All temporary hierarchy/layout changes are
// restored before an unrelated GenericListUI screen is drawn. No OnDestroy hook.
[DefaultExecutionOrder(10000)]
internal sealed class DebugMenuPages : MonoBehaviour
{
    private readonly DebugMenuPageState _state = new();
    private readonly List<(GameObject Object, bool Active)> _nativeRoots = new();
    private readonly List<(Behaviour Component, bool Enabled)> _nativeLayout = new();
    private readonly Vector3[] _corners = new Vector3[4];
    private RectTransform _panel, _body, _content;
    private RectSnapshot _originalContent;
    private CanvasGroup _visibility;
    private float _originalAlpha;
    private bool _originalBlocks, _originalInteractable;
    private bool _attached, _pending, _searchDirty;
    private int _drawFrame, _page;
    private Vector2 _lastSize;
    private Row[] _rows = Array.Empty<Row>();
    private Row[] _matches = Array.Empty<Row>();
    private readonly List<Row> _visibleRows = new();
    private string[] _searchLabels = Array.Empty<string>();
    private DebugMenuPageLayout _layout;
    private Button _previous, _next, _close;
    private TextMeshProUGUI _pageLabel;
    private TMP_InputField _search;
    private Button _clearSearch;
    private TextMeshProUGUI _emptyLabel;
    internal bool IsSearchFocused => _search != null && _search.isFocused;

    internal void Begin(string screen, GameObject contentRoot)
    {
        // Release focus before changing screens; an old input must not modify
        // the new screen's search during its disable/end-edit events.
        if (_search != null) _search.DeactivateInputField();
        _state.Begin(screen);
        if (screen == null)
        {
            RestoreNative();
            return;
        }
        if (!_attached) Attach(contentRoot);
        if (!_attached) return;
        // Hide only rendering/raycasting, never the content GameObject: native
        // HandleInstantiated needs to find the new rows' active text children.
        _visibility.alpha = 0;
        _visibility.blocksRaycasts = false;
        _pending = true;
        _drawFrame = Time.frameCount;
        _visibleRows.Clear();
        _rows = Array.Empty<Row>();
        _matches = Array.Empty<Row>();
        _searchLabels = Array.Empty<string>();
        _layout = null;
        _panel.gameObject.SetActive(true);
        _previous.interactable = _next.interactable = false;
        _pageLabel.text = "";
        _emptyLabel.gameObject.SetActive(false);
        _search.SetTextWithoutNotify(_state.Query);
        _clearSearch.interactable = _state.Query.Length > 0;
        _searchDirty = false;
    }

    private void Attach(GameObject contentRoot)
    {
        _content = contentRoot != null ? contentRoot.transform as RectTransform : null;
        if (_content == null) return;
        _originalContent = new RectSnapshot(_content);
        // Capture before adding the panel. The modal input shield is separate.
        foreach (Transform child in transform)
        {
            if (child == _panel || child.name == "SaltExtraDebug_ClickShield") continue;
            _nativeRoots.Add((child.gameObject, child.gameObject.activeSelf));
        }
        ScrollRect scroll = _content.GetComponentInParent<ScrollRect>(true);
        if (scroll != null) SaveAndDisable(scroll);
        foreach (LayoutGroup group in _content.GetComponents<LayoutGroup>()) SaveAndDisable(group);
        foreach (ContentSizeFitter fitter in _content.GetComponents<ContentSizeFitter>()) SaveAndDisable(fitter);
        _visibility = _content.GetComponent<CanvasGroup>();
        if (_visibility == null) _visibility = _content.gameObject.AddComponent<CanvasGroup>();
        _originalAlpha = _visibility.alpha;
        _originalBlocks = _visibility.blocksRaycasts;
        _originalInteractable = _visibility.interactable;
        if (_panel == null) CreatePanel();
        _content.SetParent(_body, false);
        Stretch(_content, Vector2.zero, Vector2.zero);
        _content.localScale = Vector3.one;
        _content.localRotation = Quaternion.identity;
        foreach (var entry in _nativeRoots) entry.Object.SetActive(false);
        _attached = true;
        SizePanel();
    }

    private void SaveAndDisable(Behaviour component)
    {
        _nativeLayout.Add((component, component.enabled));
        component.enabled = false;
    }

    private void RestoreNative()
    {
        _visibleRows.Clear();
        _pending = false;
        _layout = null;
        _rows = Array.Empty<Row>();
        _matches = Array.Empty<Row>();
        _searchLabels = Array.Empty<string>();
        _searchDirty = false;
        if (!_attached) return;
        _originalContent.Restore(_content);
        _visibility.alpha = _originalAlpha;
        _visibility.blocksRaycasts = _originalBlocks;
        _visibility.interactable = _originalInteractable;
        foreach (var entry in _nativeLayout)
            if (entry.Component != null) entry.Component.enabled = entry.Enabled;
        foreach (var entry in _nativeRoots)
            if (entry.Object != null) entry.Object.SetActive(entry.Active);
        _nativeLayout.Clear();
        _nativeRoots.Clear();
        _panel.gameObject.SetActive(false);
        _attached = false;
    }

    private void CreatePanel()
    {
        Image nativeBackground = transform.Find("Background")?.GetComponent<Image>();
        _panel = MakeRect("SaltExtraDebug_Window", transform);
        _panel.anchorMin = _panel.anchorMax = _panel.pivot = new Vector2(0.5f, 0.5f);
        Image background = _panel.gameObject.AddComponent<Image>();
        if (nativeBackground != null) CopyImage(nativeBackground, background);
        else background.color = new Color(0.18f, 0.21f, 0.27f, 0.98f);
        _body = MakeRect("Pages", _panel);
        Stretch(_body, new Vector2(14, 58), new Vector2(-14, -116));
        _body.gameObject.AddComponent<RectMask2D>();

        TextMeshProUGUI template = _content.GetComponentInChildren<TextMeshProUGUI>(true);
        if (template == null)
            template = Resources.Load<GameObject>("MiscPrefabs/ListUI/ListUIItemPrefab_Generic")
                .GetComponentInChildren<TextMeshProUGUI>(true);
        TextMeshProUGUI title = MakeText("Title", _panel, template, "Debug Menu");
        Stretch(title.rectTransform, new Vector2(18, -54), new Vector2(-70, -8));
        title.rectTransform.anchorMin = new Vector2(0, 1);
        title.alignment = TextAlignmentOptions.MidlineLeft;
        title.fontSize = 28;
        CreateSearchBar(template);
        _emptyLabel = MakeText("SearchEmpty", _body, template, "No matching entries");
        Stretch(_emptyLabel.rectTransform, new Vector2(16, 16), new Vector2(-16, -16));
        _emptyLabel.gameObject.SetActive(false);
        _previous = MakeNavigation("Previous", _panel, template, () => ShowPage(_page - 1));
        Place(_previous.transform as RectTransform, new Vector2(0, 0), new Vector2(14, 10), new Vector2(150, 38));
        _next = MakeNavigation("Next", _panel, template, () => ShowPage(_page + 1));
        Place(_next.transform as RectTransform, new Vector2(1, 0), new Vector2(-14, 10), new Vector2(150, 38));
        _pageLabel = MakeText("PageNumber", _panel, template, "");
        _pageLabel.enableAutoSizing = true;
        _pageLabel.fontSizeMin = 14;
        _pageLabel.fontSizeMax = 24;
        Stretch(_pageLabel.rectTransform, new Vector2(176, 10), new Vector2(-176, 48));
        _pageLabel.rectTransform.anchorMax = new Vector2(1, 0);
        RefreshCloseButton();
    }

    private void CreateSearchBar(TextMeshProUGUI template)
    {
        RectTransform root = MakeRect("Search", _panel);
        root.gameObject.SetActive(false);
        Stretch(root, new Vector2(14, -104), new Vector2(-112, -62));
        root.anchorMin = new Vector2(0, 1);
        Image background = root.gameObject.AddComponent<Image>();
        Image native = Resources.Load<GameObject>("MiscPrefabs/ListUI/ListUIItemPrefab_Generic").GetComponent<Image>();
        if (native != null) CopyImage(native, background);
        background.color = new Color(0.36f, 0.40f, 0.50f, 1);
        RectTransform viewport = MakeRect("TextArea", root);
        Stretch(viewport, new Vector2(12, 5), new Vector2(-12, -5));
        viewport.gameObject.AddComponent<RectMask2D>();
        TextMeshProUGUI text = MakeText("Text", viewport, template, "");
        Stretch(text.rectTransform, Vector2.zero, Vector2.zero);
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.enableWordWrapping = false;
        text.richText = false;
        TextMeshProUGUI placeholder = MakeText("Placeholder", viewport, template, "Search functions, NPCs, items...");
        Stretch(placeholder.rectTransform, Vector2.zero, Vector2.zero);
        placeholder.alignment = TextAlignmentOptions.MidlineLeft;
        placeholder.enableWordWrapping = false;
        placeholder.color = new Color(1, 1, 1, 0.55f);

        // Fresh input component: no cloned dialogue submit/validation handlers.
        _search = root.gameObject.AddComponent<TMP_InputField>();
        _search.textViewport = viewport;
        _search.textComponent = text;
        _search.placeholder = placeholder;
        _search.targetGraphic = background;
        _search.contentType = TMP_InputField.ContentType.Standard;
        _search.lineType = TMP_InputField.LineType.SingleLine;
        _search.characterLimit = 128;
        _search.richText = false;
        _search.restoreOriginalTextOnEscape = false;
        _search.customCaretColor = true;
        _search.caretColor = Color.white;
        _search.caretWidth = 2;
        _search.selectionColor = new Color(0.35f, 0.6f, 1, 0.5f);
        _search.onValueChanged.AddListener(SearchChanged);
        _clearSearch = MakeNavigation("Clear", _panel, template, ClearSearch);
        Place(_clearSearch.transform as RectTransform, Vector2.one, new Vector2(-14, -62), new Vector2(88, 42));
        root.gameObject.SetActive(true);
    }

    private void SearchChanged(string query)
    {
        if (_state.Screen == null) return;
        _clearSearch.interactable = !string.IsNullOrEmpty(query);
        if (_state.SetQuery(query)) _searchDirty = true;
    }

    private void ClearSearch()
    {
        _search.SetTextWithoutNotify("");
        SearchChanged("");
        _search.Select();
        _search.ActivateInputField();
    }

    internal void RefreshCloseButton()
    {
        if (_panel == null || _close != null) return;
        Button inventoryClose = PauseMenuManager.Instance != null
            ? AccessTools.Field(typeof(PauseMenuManager), "closeButton").GetValue(PauseMenuManager.Instance) as Button : null;
        if (inventoryClose != null)
        {
            // Clone the actual inventory selection-mode X (sprite, font,
            // colors and button transitions), not a visual approximation.
            _close = Instantiate(inventoryClose.gameObject, _panel, false).GetComponent<Button>();
            _close.gameObject.name = "SaltExtraDebug_CloseButton";
            // Remove BOTH persistent and runtime inventory callbacks.
            _close.onClick = new Button.ButtonClickedEvent();
            // An inactive clone has not had Awake yet; let its native Awake
            // initialize the sound on opening instead of clearing its clip.
            if (_close.gameObject.activeInHierarchy)
                _close.GetComponent<ButtonSoundPlayer>()?.Subscribe();
            foreach (TextMeshProUGUI text in _close.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                Stretch(text.rectTransform, Vector2.zero, Vector2.zero);
                text.raycastTarget = false;
            }
        }
        else
        {
            _close = MakeNavigation("X", _panel, _pageLabel, null);
            _close.gameObject.name = "SaltExtraDebug_CloseButton";
        }
        _close.interactable = true;
        // Do not retain explicit keyboard-navigation links into the inventory.
        _close.navigation = new Navigation { mode = Navigation.Mode.Automatic };
        _close.onClick.AddListener(() => GetComponent<GenericListUI>().Close());
        Place(_close.transform as RectTransform, Vector2.one, new Vector2(-8, -8), new Vector2(44, 44));
        _close.gameObject.SetActive(true);
        _close.transform.SetAsLastSibling();
    }

    private void LateUpdate()
    {
        if (!_attached || _state.Screen == null) return;
        Vector2 size = SizePanel();
        if (_pending)
        {
            if (Time.frameCount <= _drawFrame) return;
            // Old native rows use Destroy, not DestroyImmediate. Waiting one
            // frame also includes appended cheat buttons from ShowDebugOptions.
            _rows = _content.Cast<Transform>().Select(child => new Row(child as RectTransform)).ToArray();
            _visibleRows.AddRange(_rows); // Native Draw initially shows every row.
            _searchLabels = _rows.Select(row => row.SearchText).ToArray();
            _pending = false;
            Reflow(size);
        }
        else if (_searchDirty || size != _lastSize) Reflow(size);
    }

    private Vector2 SizePanel()
    {
        Canvas canvas = GetComponentInParent<Canvas>();
        RectTransform canvasRect = canvas != null ? canvas.rootCanvas.transform as RectTransform : null;
        if (canvasRect == null) return _body.rect.size;
        canvasRect.GetWorldCorners(_corners);
        Vector3 lower = transform.InverseTransformPoint(_corners[0]);
        Vector3 upper = transform.InverseTransformPoint(_corners[2]);
        Vector3 position = (lower + upper) * 0.5f;
        var size = new Vector2(Mathf.Min(1440, Mathf.Abs(upper.x - lower.x) * 0.9f),
            Mathf.Min(820, Mathf.Abs(upper.y - lower.y) * 0.86f));
        if (_panel.localPosition != position) _panel.localPosition = position;
        if (_panel.sizeDelta != size) _panel.sizeDelta = size;
        return _body.rect.size;
    }

    private void Reflow(Vector2 size)
    {
        if (size.x < 1 || size.y < 1)
        {
            _searchDirty = true; // Retry when a minimized window returns to its old size.
            return;
        }
        _lastSize = size;
        if (_layout == null || _searchDirty)
            _matches = _state.Query.Length == 0 ? _rows :
                DebugMenuSearch.FindMatches(_searchLabels, _state.Query).Select(index => _rows[index]).ToArray();
        _layout = DebugMenuPageLayout.Build(size.x, size.y,
            _matches.Select(row => row.NaturalWidth).ToArray(), (i, width) => _matches[i].Measure(width));
        ShowPage(_layout.PageForItem(_state.FirstItem));
        _searchDirty = false;
        _visibility.alpha = 1;
        _visibility.blocksRaycasts = _visibility.interactable = true;
    }

    private void ShowPage(int page)
    {
        if (_layout == null) return;
        _page = Mathf.Clamp(page, 0, _layout.PageStarts.Count - 1);
        // Work only on the outgoing and incoming pages after the first draw.
        // Keep shared results active (including their button/focus state).
        int start = _layout.PageStarts[_page], end = _layout.EndOfPage(_page);
        for (int i = start; i < end; i++) _matches[i].OnPage = true;
        foreach (Row old in _visibleRows)
            if (!old.OnPage) old.Rect.gameObject.SetActive(false);
        _visibleRows.Clear();
        for (int i = start; i < end; i++)
        {
            Row row = _matches[i];
            row.OnPage = false;
            if (!row.Rect.gameObject.activeSelf) row.Rect.gameObject.SetActive(true);
            row.Apply(_layout.Cells[i]);
            _visibleRows.Add(row);
        }
        _state.Save(_layout.PageStarts[_page]);
        _previous.interactable = _page > 0;
        _next.interactable = _page + 1 < _layout.PageStarts.Count;
        _pageLabel.text = $"Page {_page + 1} / {_layout.PageStarts.Count}";
        if (_state.Query.Length > 0) _pageLabel.text += $"  |  {_matches.Length} / {_rows.Length} matches";
        bool empty = _matches.Length == 0;
        _emptyLabel.text = _state.Query.Length > 0 ? "No matching entries. Try another search or Clear." : "No entries available.";
        _emptyLabel.gameObject.SetActive(empty);
        if (empty) _pageLabel.text = "0 entries";
    }

    private sealed class Row
    {
        internal readonly RectTransform Rect;
        internal readonly string SearchText;
        internal bool OnPage;
        internal readonly float NaturalWidth;
        private readonly float _suffixWidth;
        private float _measuredWidth = -1, _measuredHeight;
        private readonly TextMeshProUGUI _name, _suffix;
        internal Row(RectTransform rect)
        {
            Rect = rect;
            var texts = rect.GetComponentsInChildren<TextMeshProUGUI>(true);
            _name = texts.Length > 0 ? texts[0] : null;
            _suffix = texts.Length > 1 ? texts[1] : null;
            SearchText = DebugMenuSearch.PlainText((_name != null ? _name.text : "")
                + " " + (_suffix != null ? _suffix.text : ""));
            foreach (TextMeshProUGUI text in texts)
            {
                text.enableAutoSizing = false;
                text.fontSize = Mathf.Min(text.fontSize, 26);
                text.enableWordWrapping = true;
                text.overflowMode = TextOverflowModes.Overflow;
                text.raycastTarget = false;
                text.margin = Vector4.zero;
            }
            float nameWidth = PreferredWidth(_name);
            _suffixWidth = HasSuffix ? PreferredWidth(_suffix) : 0;
            NaturalWidth = 64 + nameWidth + (HasSuffix ? _suffixWidth + 14 : 0);
        }
        private static float PreferredWidth(TextMeshProUGUI text) => text == null ? 0 :
            text.GetPreferredValues(text.text, float.PositiveInfinity, float.PositiveInfinity).x;
        private bool HasSuffix => _suffix != null && !string.IsNullOrEmpty(_suffix.text);
        private float ReservedSuffix(float width) => HasSuffix ? Mathf.Min(_suffixWidth + 4, Mathf.Max(40, (width - 64) * 0.35f)) : 0;
        internal float Measure(float width)
        {
            if (_measuredWidth == width) return _measuredHeight;
            float suffix = ReservedSuffix(width);
            float available = Mathf.Max(1, width - 60 - (HasSuffix ? suffix + 12 : 0));
            float nameHeight = _name != null ? _name.GetPreferredValues(_name.text, available, float.PositiveInfinity).y : 30;
            float suffixHeight = HasSuffix ? _suffix.GetPreferredValues(_suffix.text, suffix, float.PositiveInfinity).y : 0;
            _measuredWidth = width;
            return _measuredHeight = Mathf.Max(44, Mathf.Max(nameHeight, suffixHeight) + 16);
        }
        internal void Apply(DebugMenuPageLayout.Cell cell)
        {
            Place(Rect, new Vector2(0, 1), new Vector2(cell.X, -cell.Y), new Vector2(cell.Width, cell.Height));
            float suffix = ReservedSuffix(cell.Width);
            if (_name != null)
            {
                Stretch(_name.rectTransform, new Vector2(48, 8), new Vector2(-12 - (HasSuffix ? suffix + 12 : 0), -8));
                _name.alignment = TextAlignmentOptions.MidlineLeft;
            }
            if (_suffix != null)
            {
                Stretch(_suffix.rectTransform, new Vector2(-12 - suffix, 8), new Vector2(-12, -8));
                _suffix.rectTransform.anchorMin = new Vector2(1, 0);
                _suffix.alignment = TextAlignmentOptions.MidlineRight;
            }
            // Only exceptional multi-paragraph inspector values need shrinking;
            // ordinary labels wrap at their measured, unchanged reading size.
            bool oversized = Measure(cell.Width) > cell.Height + 0.1f;
            if (oversized && Rect.GetComponent<Tooltip>() == null)
                Rect.gameObject.AddComponent<Tooltip>().SetText(
                    (_name != null ? _name.text : "") + (HasSuffix ? "\n" + _suffix.text : ""));
            SetAutoSize(_name, oversized);
            SetAutoSize(_suffix, oversized);
        }
        private static void SetAutoSize(TextMeshProUGUI text, bool oversized)
        {
            if (text == null) return;
            text.enableAutoSizing = oversized;
            text.fontSizeMin = 8;
            text.fontSizeMax = 26;
        }
    }

    private static RectTransform MakeRect(string name, Transform parent)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }
    private static TextMeshProUGUI MakeText(string name, Transform parent, TextMeshProUGUI template, string value)
    {
        TextMeshProUGUI text = MakeRect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
        if (template != null)
        {
            text.font = template.font;
            text.fontSharedMaterial = template.fontSharedMaterial;
        }
        text.text = value;
        text.fontSize = 24;
        text.alignment = TextAlignmentOptions.Center;
        text.color = Color.white;
        text.raycastTarget = false;
        return text;
    }
    private static Button MakeNavigation(string label, Transform parent, TextMeshProUGUI template, Action callback)
    {
        RectTransform rect = MakeRect(label, parent);
        Image image = rect.gameObject.AddComponent<Image>();
        Image native = Resources.Load<GameObject>("MiscPrefabs/ListUI/ListUIItemPrefab_Generic").GetComponent<Image>();
        if (native != null) CopyImage(native, image);
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        if (callback != null) button.onClick.AddListener(() => callback());
        TextMeshProUGUI text = MakeText("Label", rect, template, label);
        Stretch(text.rectTransform, new Vector2(6, 0), new Vector2(-6, 0));
        return button;
    }
    private static void CopyImage(Image source, Image target)
    {
        target.sprite = source.sprite;
        target.type = source.type;
        target.color = source.color;
        target.material = source.material;
        target.pixelsPerUnitMultiplier = source.pixelsPerUnitMultiplier;
    }
    private static void Stretch(RectTransform rect, Vector2 lower, Vector2 upper)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.offsetMin = lower;
        rect.offsetMax = upper;
    }
    private static void Place(RectTransform rect, Vector2 anchor, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = anchor;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }
    private sealed class RectSnapshot
    {
        private readonly Transform _parent;
        private readonly int _sibling;
        private readonly Vector2 _min, _max, _pivot, _size;
        private readonly Vector3 _position, _scale;
        private readonly Quaternion _rotation;
        internal RectSnapshot(RectTransform rect)
        {
            _parent = rect.parent; _sibling = rect.GetSiblingIndex();
            _min = rect.anchorMin; _max = rect.anchorMax; _pivot = rect.pivot;
            _size = rect.sizeDelta; _position = rect.anchoredPosition3D;
            _scale = rect.localScale; _rotation = rect.localRotation;
        }
        internal void Restore(RectTransform rect)
        {
            rect.SetParent(_parent, false); rect.SetSiblingIndex(_sibling);
            rect.anchorMin = _min; rect.anchorMax = _max; rect.pivot = _pivot;
            rect.sizeDelta = _size; rect.anchoredPosition3D = _position;
            rect.localScale = _scale; rect.localRotation = _rotation;
        }
    }
}
