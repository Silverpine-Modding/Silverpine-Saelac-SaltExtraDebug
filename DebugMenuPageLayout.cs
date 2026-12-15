using System;
using System.Collections.Generic;

namespace SaltExtraDebug;

// Pure layout/state logic; Unity supplies actual TMP text measurements.
internal sealed class DebugMenuPageLayout
{
    internal const float Gap = 10f;
    internal sealed class Cell
    {
        internal int Item, Page;
        internal float X, Y, Width, Height;
    }

    internal int Columns;
    internal readonly List<Cell> Cells = new();
    internal readonly List<int> PageStarts = new() { 0 };

    internal static DebugMenuPageLayout Build(float width, float height,
        IReadOnlyList<float> naturalWidths, Func<int, float, float> measureHeight)
    {
        if (width <= 0 || height <= 0 || float.IsNaN(width) || float.IsNaN(height)
            || float.IsInfinity(width) || float.IsInfinity(height))
            throw new ArgumentOutOfRangeException(nameof(width));

        // A long outlier can span columns; it must not make every button huge.
        var sorted = new float[naturalWidths.Count];
        for (int i = 0; i < sorted.Length; i++) sorted[i] = naturalWidths[i];
        Array.Sort(sorted);
        float typical = sorted.Length == 0 ? 360f : sorted[(sorted.Length - 1) * 3 / 4];
        float desired = Math.Max(360f, Math.Min(520f, typical / 1.2f));
        int columns = Math.Max(1, Math.Min(3, (int)((width + Gap) / (desired + Gap))));
        float columnWidth = (width - Gap * (columns - 1)) / columns;
        var layout = new DebugMenuPageLayout { Columns = columns };
        int item = 0, page = 0;
        float y = 0;
        while (item < naturalWidths.Count)
        {
            int rowStart = item;
            int used = 0;
            float rowHeight = 0;
            while (item < naturalWidths.Count && used < columns)
            {
                int span = naturalWidths[item] > columnWidth * 1.65f
                    ? Math.Min(columns, (int)Math.Ceiling((naturalWidths[item] + Gap) / (columnWidth + Gap))) : 1;
                if (used + span > columns) break;
                float cellWidth = columnWidth * span + Gap * (span - 1);
                float measured = Math.Max(44f, measureHeight(item, cellWidth));
                // Very long inspection values get the full width before any
                // emergency auto-sizing is considered by the UI renderer.
                if (measured > height && span < columns)
                {
                    span = columns;
                    cellWidth = width;
                    measured = Math.Max(44f, measureHeight(item, cellWidth));
                }
                if (used + span > columns) break;
                layout.Cells.Add(new Cell { Item = item++, X = used * (columnWidth + Gap), Width = cellWidth });
                rowHeight = Math.Max(rowHeight, Math.Min(height, measured));
                used += span;
            }
            if (y > 0 && y + rowHeight > height + 0.01f)
            {
                page++;
                layout.PageStarts.Add(rowStart);
                y = 0;
            }
            for (int index = rowStart; index < item; index++)
            {
                Cell cell = layout.Cells[index];
                cell.Page = page;
                cell.Y = y;
                cell.Height = rowHeight;
            }
            y += rowHeight + Gap;
        }
        return layout;
    }

    internal int PageForItem(int item)
    {
        int index = PageStarts.BinarySearch(item);
        return index >= 0 ? index : Math.Max(0, ~index - 1);
    }

    internal int EndOfPage(int page) => page + 1 < PageStarts.Count ? PageStarts[page + 1] : Cells.Count;
}

internal sealed class DebugMenuPageState
{
    private sealed class ScreenState
    {
        internal string Query = "";
        internal int FirstItem, UnfilteredFirstItem;
    }
    private readonly Dictionary<string, ScreenState> _screens = new(StringComparer.Ordinal);
    internal string Screen { get; private set; }
    private ScreenState Current => Screen != null ? _screens[Screen] : null;
    internal int FirstItem => Current?.FirstItem ?? 0;
    internal string Query => Current?.Query ?? "";
    internal void Begin(string screen)
    {
        Screen = screen;
        if (screen != null && !_screens.ContainsKey(screen)) _screens.Add(screen, new ScreenState());
    }
    internal void Save(int firstItem)
    {
        if (Current == null) return;
        Current.FirstItem = Math.Max(0, firstItem);
        if (Current.Query.Length == 0) Current.UnfilteredFirstItem = Current.FirstItem;
    }
    internal bool SetQuery(string query)
    {
        query = (query ?? "").Trim();
        if (Current == null || Current.Query == query) return false;
        Current.Query = query;
        Current.FirstItem = query.Length == 0 ? Current.UnfilteredFirstItem : 0;
        return true;
    }
}
