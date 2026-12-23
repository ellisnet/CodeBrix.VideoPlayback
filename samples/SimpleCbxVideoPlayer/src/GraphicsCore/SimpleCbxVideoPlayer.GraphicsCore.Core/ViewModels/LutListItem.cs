using System;
using System.Globalization;
using SimpleCbxVideoPlayer.GraphicsCore.Video.Assets;
using SimpleCbxVideoPlayer.GraphicsCore.Video.Effects;

namespace SimpleCbxVideoPlayer.GraphicsCore.ViewModels;

/// <summary>One row of the lookup-table panel: a tick box, a name and a percentage.</summary>
internal sealed class LutListItem
{
    /// <summary>Creates the row from a catalogue entry.</summary>
    /// <param name="entry">The ".cube" file the catalogue found.</param>
    internal LutListItem(LutCatalogEntry entry) => Entry = entry;

    /// <summary>The ".cube" file.</summary>
    internal LutCatalogEntry Entry { get; }

    /// <summary>Whether this table is in the chain.</summary>
    internal bool IsChecked { get; set; }

    /// <summary>How much of the table to apply, 0 to 100.</summary>
    internal double Percent { get; private set; } = LutChainEntry.DefaultApplyAtPercent;

    /// <summary>The percentage as it is shown.</summary>
    internal string PercentText => Percent.ToString("0.#", CultureInfo.CurrentCulture);

    /// <summary>Takes a typed percentage, clamped into 0 to 100; anything unreadable leaves it as it was.</summary>
    /// <param name="typed">What was typed.</param>
    internal void CommitPercent(string typed)
    {
        if (LutChainEntry.TryParsePercent(typed, out var percent)) { Percent = percent; }
    }
}
