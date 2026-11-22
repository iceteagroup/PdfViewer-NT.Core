// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace PdfEngine;

/// <summary>The modes of the viewer: each mode (but View) is a tab with its own tool row.</summary>
public enum PdfViewerMode
{
    View, Annotate, FillAndSign, Redact,
    /// <summary>An application mode (<see cref="PdfToolbarOptions.CustomModes"/>); <see cref="PdfViewController.CustomModeId"/> says which.</summary>
    Custom,
}

/// <summary>The built-in modes offered as tabs (View is always there).</summary>
[Flags]
public enum PdfModes
{
    None = 0,
    Annotate = 1,
    FillAndSign = 2,
    Redact = 4,
    All = Annotate | FillAndSign | Redact,
}

/// <summary>The tools of the Annotate mode.</summary>
[Flags]
public enum PdfAnnotateTools
{
    None = 0, Highlight = 1, Underline = 2, StrikeOut = 4, Draw = 8, Text = 16, Note = 32,
    All = Highlight | Underline | StrikeOut | Draw | Text | Note,
}

/// <summary>The tools of the Fill &amp; Sign mode.</summary>
[Flags]
public enum PdfSignTools
{
    None = 0, FormFieldHighlight = 1, Signature = 2, Stamp = 4, Text = 8,
    All = FormFieldHighlight | Signature | Stamp | Text,
}

/// <summary>The parts of the viewer an application can leave out.</summary>
[Flags]
public enum PdfFeatures
{
    None = 0,
    /// <summary>The menu button (its items follow their own flags).</summary>
    Menu = 1 << 0,
    Open = 1 << 1,
    Save = 1 << 2,
    Print = 1 << 3,
    /// <summary>The sidebar button and the sidebar.</summary>
    Sidebar = 1 << 4,
    /// <summary>Page thumbnails in the sidebar.</summary>
    Pages = 1 << 5,
    /// <summary>The outline (bookmarks) in the sidebar.</summary>
    Outline = 1 << 6,
    /// <summary>Attachments in the sidebar (open, save; add and remove when editing is allowed).</summary>
    Attachments = 1 << 7,
    /// <summary>The fit button and the zoom slider.</summary>
    Zoom = 1 << 8,
    /// <summary>The hand and select tools.</summary>
    Tools = 1 << 9,
    /// <summary>The search button and panel.</summary>
    Search = 1 << 10,
    /// <summary>The comments button and panel.</summary>
    Comments = 1 << 11,
    /// <summary>The floating page navigator.</summary>
    PageNavigator = 1 << 12,
    /// <summary>Rotate view (menu).</summary>
    Rotate = 1 << 13,
    /// <summary>Page layouts (menu).</summary>
    PageLayout = 1 << 14,
    /// <summary>Document properties (menu).</summary>
    Properties = 1 << 15,
    All = (1 << 16) - 1,
}

/// <summary>How mode tabs are shown.</summary>
public enum PdfTabStyle
{
    /// <summary>The mode's name.</summary>
    Text,
    /// <summary>The mode's icon (the name as a tooltip): no tab text to translate.</summary>
    Icons,
}

/// <summary>Where an application's toolbar item goes.</summary>
public enum PdfToolbarZone
{
    /// <summary>The left part of the bar, after the built-in items.</summary>
    Left,
    /// <summary>The right part of the bar, before search and comments.</summary>
    Right,
    /// <summary>The tool row of a mode (<see cref="PdfToolbarItem.Mode"/>), after its tools.</summary>
    ToolRow,
    /// <summary>The menu, at its end.</summary>
    Menu,
}

/// <summary>
/// An application's toolbar item: a button with an icon and a tooltip running an action, or one of the viewer's tools
/// (<see cref="Tool"/>) in an application mode.
/// </summary>
public sealed class PdfToolbarItem
{
    /// <summary>A name for the application (not shown).</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>The icon (required for buttons on the bar and in tool rows).</summary>
    public PdfIconData? Icon { get; set; }

    /// <summary>The tooltip, or the menu item's text.</summary>
    public string Text { get; set; } = string.Empty;

    public PdfToolbarZone Zone { get; set; } = PdfToolbarZone.Right;

    /// <summary>For <see cref="PdfToolbarZone.ToolRow"/>: the mode whose row shows it.</summary>
    public PdfViewerMode Mode { get; set; } = PdfViewerMode.Annotate;

    /// <summary>A viewer tool instead of an action: the item selects it (in a custom mode's row).</summary>
    public PdfTool? Tool { get; set; }

    /// <summary>Runs when the item is clicked.</summary>
    public Action<PdfViewController>? Click { get; set; }

    public bool IsEnabled { get; set; } = true;

    /// <summary>A built-in tool as an item (for a custom mode).</summary>
    public static PdfToolbarItem ForTool(PdfTool tool) => new() { Id = "tool:" + tool, Tool = tool, Zone = PdfToolbarZone.ToolRow, Mode = PdfViewerMode.Custom };
}

/// <summary>An application mode: a tab with its own tool row.</summary>
public sealed class PdfCustomMode
{
    public PdfCustomMode(string id, string header, PdfIconData? icon = null)
    {
        Id = id;
        Header = header;
        Icon = icon;
    }

    public string Id { get; }
    public string Header { get; set; }
    public PdfIconData? Icon { get; set; }

    /// <summary>The items of its tool row (built-in tools with <see cref="PdfToolbarItem.ForTool"/>, or buttons).</summary>
    public IList<PdfToolbarItem> Items { get; } = new List<PdfToolbarItem>();
}

/// <summary>
/// What the viewer's toolbar offers: modes, tools, features, tab style, application items and modes. Shared by the
/// WinForms and the WPF viewers, so the same settings give the same viewer. Changes apply at once (<see cref="Changed"/>).
/// </summary>
public sealed class PdfToolbarOptions
{
    private PdfModes _modes = PdfModes.All;
    private PdfAnnotateTools _annotateTools = PdfAnnotateTools.All;
    private PdfSignTools _signTools = PdfSignTools.All;
    private PdfFeatures _features = PdfFeatures.All;
    private PdfTabStyle _tabStyle = PdfTabStyle.Text;

    public PdfToolbarOptions()
    {
        var items = new ObservableCollection<PdfToolbarItem>();
        items.CollectionChanged += (_, _) => OnChanged();
        Items = items;
        var modes = new ObservableCollection<PdfCustomMode>();
        modes.CollectionChanged += (_, _) => OnChanged();
        CustomModes = modes;
    }

    /// <summary>The modes offered as tabs; with none (and no custom mode) the tabs are hidden: a pure viewer.</summary>
    public PdfModes Modes { get => _modes; set => Set(ref _modes, value); }

    public PdfAnnotateTools AnnotateTools { get => _annotateTools; set => Set(ref _annotateTools, value); }

    public PdfSignTools SignTools { get => _signTools; set => Set(ref _signTools, value); }

    public PdfFeatures Features { get => _features; set => Set(ref _features, value); }

    public PdfTabStyle TabStyle { get => _tabStyle; set => Set(ref _tabStyle, value); }

    /// <summary>The application's buttons (on the bar, in tool rows, in the menu).</summary>
    public IList<PdfToolbarItem> Items { get; }

    /// <summary>The application's modes (tabs after the built-in ones).</summary>
    public IList<PdfCustomMode> CustomModes { get; }

    /// <summary>True when a feature is on.</summary>
    public bool Has(PdfFeatures feature) => (_features & feature) == feature;

    /// <summary>True when there is at least one tab beyond View.</summary>
    public bool HasModes => _modes != PdfModes.None || CustomModes.Count > 0;

    /// <summary>Adds an application mode.</summary>
    public PdfCustomMode AddMode(string id, string header, PdfIconData? icon, params PdfToolbarItem[] items)
    {
        var mode = new PdfCustomMode(id, header, icon);
        foreach (PdfToolbarItem item in items)
        {
            item.Zone = PdfToolbarZone.ToolRow;
            item.Mode = PdfViewerMode.Custom;
            mode.Items.Add(item);
        }
        CustomModes.Add(mode);
        return mode;
    }

    /// <summary>Something changed: the controls rebuild their toolbar.</summary>
    public event EventHandler? Changed;

    /// <summary>Raises <see cref="Changed"/> (after changing an item or a custom mode in place).</summary>
    public void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private void Set<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        OnChanged();
    }
}
