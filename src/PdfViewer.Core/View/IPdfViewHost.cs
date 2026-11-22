// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;

namespace PdfEngine;

/// <summary>What the view controller needs from the UI control hosting it.</summary>
public interface IPdfViewHost
{
    /// <summary>Runs an action on the UI thread, later (BeginInvoke, Dispatcher.BeginInvoke).</summary>
    void Post(Action action);

    /// <summary>True on the UI thread.</summary>
    bool CheckAccess();

    /// <summary>Repaints the view (the pages and the overlays).</summary>
    void Invalidate();
}
