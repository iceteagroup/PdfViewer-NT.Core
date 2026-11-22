// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace PdfEngine;

/// <summary>
/// The colors of the viewer's chrome (toolbars, tool rows, panels, page area). The controls start from
/// <see cref="Light"/> or <see cref="Dark"/> after their framework's theme; an application changes any color
/// (<c>viewer.Theme.Accent = ...</c>), and the controls redraw.
/// </summary>
public sealed class PdfViewerTheme
{
    private PdfColor _background, _foreground, _muted, _line, _hover, _accent, _accentSoft, _toolRow, _canvas, _danger, _pageShadow;

    public PdfViewerTheme(PdfColor background, PdfColor foreground, PdfColor muted, PdfColor line, PdfColor hover,
        PdfColor accent, PdfColor accentSoft, PdfColor toolRow, PdfColor canvas, PdfColor danger, PdfColor pageShadow, bool isDark)
    {
        _background = background; _foreground = foreground; _muted = muted; _line = line; _hover = hover;
        _accent = accent; _accentSoft = accentSoft; _toolRow = toolRow; _canvas = canvas; _danger = danger; _pageShadow = pageShadow;
        IsDark = isDark;
    }

    /// <summary>Light colors (the default on a light system theme).</summary>
    public static PdfViewerTheme Light => new(
        background: PdfColor.FromRgb(0xFF, 0xFF, 0xFF), foreground: PdfColor.FromRgb(0x1F, 0x24, 0x30), muted: PdfColor.FromRgb(0x6B, 0x72, 0x80),
        line: PdfColor.FromRgb(0xE5, 0xE7, 0xEB), hover: PdfColor.FromRgb(0xF1, 0xF3, 0xF6), accent: PdfColor.FromRgb(0x2F, 0x6F, 0xED),
        accentSoft: PdfColor.FromRgb(0xE8, 0xEF, 0xFF), toolRow: PdfColor.FromRgb(0xFA, 0xFB, 0xFC), canvas: PdfColor.FromRgb(0xEC, 0xEF, 0xF3),
        danger: PdfColor.FromRgb(0xD0, 0x34, 0x2C), pageShadow: PdfColor.FromArgb(60, 0, 0, 0), isDark: false);

    /// <summary>Dark colors (the default on a dark system theme).</summary>
    public static PdfViewerTheme Dark => new(
        background: PdfColor.FromRgb(0x1C, 0x20, 0x29), foreground: PdfColor.FromRgb(0xE6, 0xE9, 0xEF), muted: PdfColor.FromRgb(0x9A, 0xA3, 0xB2),
        line: PdfColor.FromRgb(0x2E, 0x34, 0x40), hover: PdfColor.FromRgb(0x26, 0x2C, 0x38), accent: PdfColor.FromRgb(0x6B, 0x9B, 0xFF),
        accentSoft: PdfColor.FromRgb(0x26, 0x35, 0x53), toolRow: PdfColor.FromRgb(0x20, 0x25, 0x2F), canvas: PdfColor.FromRgb(0x11, 0x14, 0x1A),
        danger: PdfColor.FromRgb(0xEF, 0x5F, 0x57), pageShadow: PdfColor.FromArgb(140, 0, 0, 0), isDark: true);

    /// <summary>True for a dark theme (icons of applications may differ).</summary>
    public bool IsDark { get; }

    /// <summary>The bars and panels.</summary>
    public PdfColor Background { get => _background; set => Set(ref _background, value); }
    /// <summary>Text and icons.</summary>
    public PdfColor Foreground { get => _foreground; set => Set(ref _foreground, value); }
    /// <summary>Secondary text (page numbers, counts, inactive tabs).</summary>
    public PdfColor Muted { get => _muted; set => Set(ref _muted, value); }
    /// <summary>Separators and borders.</summary>
    public PdfColor Line { get => _line; set => Set(ref _line, value); }
    /// <summary>The fill of a hovered button, of the zoom control and of segmented switches.</summary>
    public PdfColor Hover { get => _hover; set => Set(ref _hover, value); }
    /// <summary>The active tool, the selected tab, the slider, focus outlines.</summary>
    public PdfColor Accent { get => _accent; set => Set(ref _accent, value); }
    /// <summary>The fill of the active tool.</summary>
    public PdfColor AccentSoft { get => _accentSoft; set => Set(ref _accentSoft, value); }
    /// <summary>The tool row under the bar.</summary>
    public PdfColor ToolRow { get => _toolRow; set => Set(ref _toolRow, value); }
    /// <summary>The area behind the pages.</summary>
    public PdfColor Canvas { get => _canvas; set => Set(ref _canvas, value); }
    /// <summary>Destructive actions (apply redactions).</summary>
    public PdfColor Danger { get => _danger; set => Set(ref _danger, value); }
    /// <summary>The shadow under the pages.</summary>
    public PdfColor PageShadow { get => _pageShadow; set => Set(ref _pageShadow, value); }

    /// <summary>A color changed: the controls redraw.</summary>
    public event EventHandler? Changed;

    /// <summary>Copies every color of another theme (one Changed event).</summary>
    public void CopyFrom(PdfViewerTheme other)
    {
        _background = other._background; _foreground = other._foreground; _muted = other._muted; _line = other._line;
        _hover = other._hover; _accent = other._accent; _accentSoft = other._accentSoft; _toolRow = other._toolRow;
        _canvas = other._canvas; _danger = other._danger; _pageShadow = other._pageShadow;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Set(ref PdfColor field, PdfColor value)
    {
        if (field == value)
            return;
        field = value;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// The texts of the viewer (tooltips, menu items, tab headers, panel titles), in English. An application translates
/// or rewords any of them: <c>viewer.Strings["Mode.Annotate"] = "Kommentieren"</c>, or <see cref="Load"/> a whole table.
/// </summary>
public sealed class PdfViewerStrings
{
    private readonly Dictionary<string, string> _overrides = new(StringComparer.Ordinal);

    /// <summary>The text of a key: the application's, else the built-in English one, else the key.</summary>
    public string this[string key]
    {
        get => _overrides.TryGetValue(key, out string? text) ? text : s_english.TryGetValue(key, out text) ? text : key;
        set
        {
            _overrides[key] = value ?? throw new ArgumentNullException(nameof(value));
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The text of a key, with the English text to use when the key is not built in (the controls' own dialogs).</summary>
    public string Get(string key, string english) =>
        _overrides.TryGetValue(key, out string? text) ? text : s_english.TryGetValue(key, out text) ? text : english;

    /// <summary>Sets many texts at once (a translation).</summary>
    public void Load(IEnumerable<KeyValuePair<string, string>> texts)
    {
        foreach (var pair in texts)
            _overrides[pair.Key] = pair.Value;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The keys and English texts of the built-in strings (a starting point for a translation).</summary>
    public static IReadOnlyDictionary<string, string> English => s_english;

    /// <summary>A text changed: the controls update.</summary>
    public event EventHandler? Changed;

    private static readonly Dictionary<string, string> s_english = new(StringComparer.Ordinal)
    {
        ["Mode.View"] = "View",
        ["Mode.Annotate"] = "Annotate",
        ["Mode.FillAndSign"] = "Fill & Sign",
        ["Mode.Redact"] = "Redact",
        ["Menu"] = "Menu",
        ["Menu.Open"] = "Open…",
        ["Menu.Save"] = "Save",
        ["Menu.SaveAs"] = "Save as…",
        ["Menu.Print"] = "Print…",
        ["Menu.PageLayout"] = "Page layout",
        ["Menu.SinglePage"] = "Single page",
        ["Menu.Continuous"] = "Continuous",
        ["Menu.TwoPages"] = "Two pages",
        ["Menu.TwoPagesContinuous"] = "Two pages, continuous",
        ["Menu.CoverPage"] = "Cover page",
        ["Menu.RotateView"] = "Rotate view",
        ["Menu.Flatten"] = "Flatten annotations",
        ["Menu.Properties"] = "Document properties",
        ["Sidebar"] = "Sidebar",
        ["Sidebar.Pages"] = "Pages",
        ["Sidebar.Outline"] = "Outline",
        ["Sidebar.Attachments"] = "Attachments",
        ["Zoom"] = "Zoom",
        ["Zoom.FitWidth"] = "Fit width",
        ["Zoom.FitPage"] = "Fit page",
        ["Zoom.In"] = "Zoom in",
        ["Zoom.Out"] = "Zoom out",
        ["Tool.Hand"] = "Hand",
        ["Tool.Select"] = "Select text",
        ["Tool.Highlight"] = "Highlight",
        ["Tool.Underline"] = "Underline",
        ["Tool.StrikeOut"] = "Strikeout",
        ["Tool.Draw"] = "Draw",
        ["Tool.Text"] = "Text",
        ["Tool.Note"] = "Note",
        ["Tool.Stamp"] = "Stamp",
        ["Tool.Signature"] = "Signature",
        ["Tool.FormFields"] = "Highlight form fields",
        ["Tool.RedactArea"] = "Mark an area",
        ["Tool.RedactText"] = "Mark text",
        ["Tool.Color"] = "Color",
        ["Tool.Thickness"] = "Thickness",
        ["Tool.FontSize"] = "Font size",
        ["Tool.ChangeSignature"] = "Change signature…",
        ["Undo"] = "Undo",
        ["Redo"] = "Redo",
        ["Delete"] = "Delete",
        ["Redact.Marked"] = "{0} marked",
        ["Redact.Clear"] = "Clear",
        ["Redact.Apply"] = "Apply redactions",
        ["Search"] = "Search",
        ["Search.Placeholder"] = "Search the document",
        ["Search.MatchCase"] = "Match case",
        ["Search.WholeWords"] = "Whole words",
        ["Search.Count"] = "{0} of {1}",
        ["Search.None"] = "No results",
        ["Search.Previous"] = "Previous result",
        ["Search.Next"] = "Next result",
        ["Comments"] = "Comments",
        ["Comments.None"] = "No comments",
        ["Comments.Edit"] = "Edit",
        ["Page.Previous"] = "Previous page",
        ["Page.Next"] = "Next page",
        ["Page.Of"] = "/ {0}",
        ["Close"] = "Close",
        ["More"] = "More",
        // The controls' own dialogs and panels.
        ["Attachments.Add"] = "Attach a file…",
        ["Attachments.None"] = "No attachments",
        ["Attachments.Open"] = "Open",
        ["Attachments.Remove"] = "Remove",
        ["Attachments.RemoveConfirm"] = "Remove {0} from the document?",
        ["Attachments.RemoveQuestion"] = "Remove \"{0}\" from the document?",
        ["Attachments.SaveAs"] = "Save as…",
        ["Color.More"] = "More colors…",
        ["Comments.DeleteConfirm"] = "Delete this {0}?",
        ["Flatten.Confirm"] = "The annotations and form fields of every page become part of the page content and can no longer be edited. Flatten the document?",
        ["Link"] = "Link",
        ["Link.Confirm"] = "Open {0}?",
        ["Link.Open"] = "Open link",
        ["Note.Prompt"] = "Comment:",
        ["Open.Filter"] = "PDF documents (*.pdf)|*.pdf|All files (*.*)|*.*",
        ["Password"] = "Password",
        ["Password.Prompt"] = "\"{0}\" is protected. Password:",
        ["Password.Wrong"] = "Wrong password. \"{0}\" is protected. Password:",
        ["Print.NotAllowed"] = "The document does not allow printing.",
        ["Print.NotAvailable"] = "Printing is not available on this platform.",
        ["Redact.Confirm"] = "Remove the content under {0} marked area(s) for good? This cannot be undone; the document is changed when it is saved.",
        ["Save.Filter"] = "PDF documents (*.pdf)|*.pdf",
        ["Search.Page"] = "Page {0}",
        ["Sidebar.NoOutline"] = "No outline",
        ["Stamp.Custom"] = "Custom…",
        ["Stamp.CustomPrompt"] = "Text of the stamp:",
        ["Stamp.CustomText"] = "Text of the stamp:",
        ["Stamp.CustomTitle"] = "Custom stamp",
        ["Stamp.WithDate"] = "With name and date",
        ["Viewer.Empty"] = "Open a PDF document",
        ["Viewer.Title"] = "PDF viewer",
    };
}
