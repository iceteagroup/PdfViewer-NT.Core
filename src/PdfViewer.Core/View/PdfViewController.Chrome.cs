// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;

namespace PdfEngine;

// The viewer's chrome, shared by the WinForms and the WPF controls: the mode (which tool row shows), the toolbar
// options, the theme, the icons and the texts.
public sealed partial class PdfViewController
{
    private PdfViewerMode _mode;
    private string? _customModeId;
    private bool _syncingMode;

    /// <summary>What the toolbar offers (modes, tools, features, application items).</summary>
    public PdfToolbarOptions Toolbar { get; } = new();

    /// <summary>The colors of the chrome.</summary>
    public PdfViewerTheme Theme { get; } = PdfViewerTheme.Light;

    /// <summary>The icons (replaceable one by one).</summary>
    public PdfIconSet Icons { get; } = new();

    /// <summary>The texts (translatable one by one).</summary>
    public PdfViewerStrings Strings { get; } = new();

    /// <summary>The active mode: which tool row the toolbar shows.</summary>
    public PdfViewerMode Mode
    {
        get => _mode;
        set => SetMode(value, value == PdfViewerMode.Custom ? _customModeId : null);
    }

    /// <summary>The id of the active application mode when <see cref="Mode"/> is Custom.</summary>
    public string? CustomModeId => _mode == PdfViewerMode.Custom ? _customModeId : null;

    public event EventHandler? ModeChanged;

    /// <summary>Activates an application mode (<see cref="PdfToolbarOptions.CustomModes"/>).</summary>
    public void SetCustomMode(string id) => SetMode(PdfViewerMode.Custom, id);

    private void SetMode(PdfViewerMode mode, string? customId)
    {
        if (mode == _mode && customId == _customModeId)
            return;
        _mode = mode;
        _customModeId = customId;
        // The tool follows the mode: a tool of another mode goes back to Select; Redact starts with its marker.
        if (!_syncingMode)
        {
            _syncingMode = true;
            try
            {
                if (mode == PdfViewerMode.Redact)
                    Tool = PdfTool.Redact;
                else if (mode != PdfViewerMode.Custom && !ModeHasTool(mode, _tool))
                    Tool = _tool == PdfTool.Pan ? PdfTool.Pan : PdfTool.Select;
            }
            finally
            {
                _syncingMode = false;
            }
        }
        ModeChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>True when a mode's tool row has a tool (Select and Pan belong to every mode).</summary>
    public static bool ModeHasTool(PdfViewerMode mode, PdfTool tool) => tool switch
    {
        PdfTool.Select or PdfTool.Pan => true,
        PdfTool.Highlight or PdfTool.Underline or PdfTool.StrikeOut or PdfTool.Ink or PdfTool.Note => mode == PdfViewerMode.Annotate,
        PdfTool.Text => mode is PdfViewerMode.Annotate or PdfViewerMode.FillAndSign,
        PdfTool.Signature or PdfTool.Stamp => mode == PdfViewerMode.FillAndSign,
        PdfTool.Redact => mode == PdfViewerMode.Redact,
        _ => mode == PdfViewerMode.Custom,
    };

    /// <summary>Called when the tool changes: a tool of another mode switches the mode (a tool set in code shows its row).</summary>
    private void SyncModeWithTool()
    {
        if (_syncingMode || _mode == PdfViewerMode.Custom || ModeHasTool(_mode, _tool))
            return;
        PdfViewerMode target = _tool switch
        {
            PdfTool.Signature or PdfTool.Stamp => PdfViewerMode.FillAndSign,
            PdfTool.Redact => PdfViewerMode.Redact,
            _ => PdfViewerMode.Annotate,
        };
        _syncingMode = true;
        try
        {
            SetMode(target, null);
        }
        finally
        {
            _syncingMode = false;
        }
    }
}
