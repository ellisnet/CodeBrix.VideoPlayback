using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CodeBrix.GraphicsCore.Skia;
using SimpleCbxVideoPlayer.GraphicsCore.Video.Playback;
using SimpleCbxVideoPlayer.GraphicsCore.ViewModels;

namespace SimpleCbxVideoPlayer.GraphicsCore.Views;

/// <summary>
/// The whole window, drawn by hand: the two drop-downs, the picture, the lookup-table panel, the transport and
/// the status lines, laid out as the Skia player lays them out.
/// </summary>
/// <remarks>
/// Everything is drawn on every repaint, in logical units, and each control leaves behind the rectangle it was
/// drawn in and what a press there does. The pointer is then tested against what was drawn last, newest first,
/// so an open drop-down covers what is under it.
/// </remarks>
internal sealed class PlayerView : IDisposable
{
    private const float Margin = 16;
    private const float PanelWidth = 340;
    private const float RowHeight = 40;
    private const float ChoiceHeight = 28;
    private const float ControlHeight = 32;

    private static readonly SKColor Background = new(0xFF14161B);
    private static readonly SKColor PanelColor = new(0xFF1C1F26);
    private static readonly SKColor Hairline = new(0xFF333944);
    private static readonly SKColor ControlColor = new(0xFF2A2F3A);
    private static readonly SKColor HoverColor = new(0xFF363D4B);
    private static readonly SKColor TextColor = new(0xFFE8EBF0);
    private static readonly SKColor SubtleText = new(0xFF9AA3B2);
    private static readonly SKColor MessageColor = new(0xFFF2B155);
    private static readonly SKColor Accent = new(0xFF4CA0E8);

    private readonly PlayerModel model;
    private readonly SKTypeface regular;
    private readonly SKTypeface semiBold;
    private readonly Dictionary<(float Size, bool Bold), SKFont> fonts = [];
    private readonly SKPaint paint = new() { IsAntialias = true };
    private readonly List<Target> targets = [];

    private SKCanvas canvas;
    private SKPoint pointer = new(-1, -1);
    private Action<SKPoint> dragging;
    private DropDown open;
    private SKRect openAnchor;
    private float openScroll;
    private float lutScroll;
    private SKRect lutArea;
    private SKRect choiceArea;
    private LutListItem editing;
    private string typed = string.Empty;
    private bool replaceTyped;

    /// <summary>Creates the view and loads its fonts.</summary>
    /// <param name="model">What to show.</param>
    /// <param name="fontFolder">The folder holding the font files.</param>
    /// <exception cref="FileNotFoundException">A font file is missing.</exception>
    internal PlayerView(PlayerModel model, string fontFolder)
    {
        this.model = model;
        regular = LoadFont(fontFolder, "Roboto-Regular.ttf");
        semiBold = LoadFont(fontFolder, "Roboto-SemiBold.ttf");
    }

    private enum DropDown
    {
        None,
        Video,
        RenderPath,
    }

    /// <summary>Whether a percentage is being typed, so that the window should ask for text.</summary>
    internal bool IsEditing => editing != null;

    /// <summary>Draws the window.</summary>
    /// <param name="target">The canvas, in pixels.</param>
    /// <param name="width">The window's width in pixels.</param>
    /// <param name="height">The window's height in pixels.</param>
    /// <param name="scale">Pixels to one logical unit.</param>
    internal void Draw(SKCanvas target, int width, int height, float scale)
    {
        canvas = target;
        targets.Clear();
        canvas.Clear(Background);

        //The picture is drawn first and in pixels, so that it is scaled once and not twice.
        var w = width / scale;
        var h = height / scale;
        List<string> status = Wrap(model.CorpusText, 11, w - (2 * Margin));
        List<string> message = Wrap(model.MessageText, 12, w - (2 * Margin));
        var statusTop = h - 12 - (status.Count * 15) - (message.Count * 16) - (message.Count > 0 ? 4 : 0);
        var transportTop = statusTop - 8 - ControlHeight;
        SKRect middle = new(Margin, 72, w - Margin, transportTop - 12);
        SKRect picture = new(middle.Left, middle.Top, middle.Right - PanelWidth - Margin, middle.Bottom);

        Fill(new SKRect(picture.Left * scale, picture.Top * scale, picture.Right * scale, picture.Bottom * scale), SKColors.Black, 0);

        SKRect inner = new(
            MathF.Round((picture.Left + 1) * scale), MathF.Round((picture.Top + 1) * scale),
            MathF.Round((picture.Right - 1) * scale), MathF.Round((picture.Bottom - 1) * scale));

        if (inner.Width > 0 && inner.Height > 0) { model.DrawVideo(canvas, inner); }

        canvas.Save();
        canvas.Scale(scale);
        Outline(picture, Hairline, 0);
        DrawTopRow(w);
        DrawLutPanel(new SKRect(middle.Right - PanelWidth, middle.Top, middle.Right, middle.Bottom));
        DrawTransport(new SKRect(Margin, transportTop, w - Margin, transportTop + ControlHeight));

        var line = statusTop + 11;
        foreach (var text in status) { Text(text, Margin, line, 11, SubtleText); line += 15; }

        line += message.Count > 0 ? 4 : 0;
        foreach (var text in message) { Text(text, Margin, line, 12, MessageColor); line += 16; }

        if (open != DropDown.None) { DrawChoices(h, w); }

        canvas.Restore();
    }

    /// <summary>The pointer moved.</summary>
    /// <param name="at">Where to, in logical units.</param>
    internal void PointerMoved(SKPoint at)
    {
        pointer = at;
        dragging?.Invoke(at);
    }

    /// <summary>The main button went down.</summary>
    /// <param name="at">Where, in logical units.</param>
    internal void PointerPressed(SKPoint at)
    {
        pointer = at;
        Target hit = targets.LastOrDefault(target => target.Area.Contains(at));

        //Pressing anywhere finishes a percentage that was being typed.
        CommitEditing();

        if (open != DropDown.None && !choiceArea.Contains(at))
        {
            open = DropDown.None;
            return;
        }

        if (hit == null) { return; }

        hit.Press(at);
        dragging = hit.Drag;
    }

    /// <summary>The main button came up.</summary>
    internal void PointerReleased() => dragging = null;

    /// <summary>The wheel turned.</summary>
    /// <param name="notches">How far, positive away from the person.</param>
    internal void Wheel(float notches)
    {
        if (open != DropDown.None) { openScroll -= notches * ChoiceHeight * 2; }
        else if (lutArea.Contains(pointer)) { lutScroll -= notches * RowHeight; }
    }

    /// <summary>Text was typed.</summary>
    /// <param name="text">The text.</param>
    internal void TypeText(string text)
    {
        if (editing == null || string.IsNullOrEmpty(text)) { return; }

        var digits = string.Concat(text.Where(character => char.IsAsciiDigit(character) || character is '.' or ','));

        if (digits.Length == 0) { return; }

        typed = replaceTyped ? digits : typed + digits;
        replaceTyped = false;

        if (typed.Length > 6) { typed = typed[..6]; }
    }

    /// <summary>Backspace.</summary>
    internal void Backspace()
    {
        if (editing == null) { return; }

        typed = replaceTyped || typed.Length == 0 ? string.Empty : typed[..^1];
        replaceTyped = false;
    }

    /// <summary>Enter or Tab: takes the percentage that was typed.</summary>
    internal void CommitEditing()
    {
        editing?.CommitPercent(typed);
        editing = null;
    }

    /// <summary>Escape: closes the open drop-down, or drops what was typed.</summary>
    internal void Cancel()
    {
        open = DropDown.None;
        editing = null;
    }

    /// <summary>Where a control was drawn last, in logical units, so that a test can press it.</summary>
    /// <param name="name">The control's name.</param>
    /// <returns>The middle of the control, or null when it was not drawn or is switched off.</returns>
    internal SKPoint? Find(string name)
    {
        Target target = targets.LastOrDefault(candidate => candidate.Name == name);
        return target == null ? null : new SKPoint(target.Area.MidX, target.Area.MidY);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (SKFont font in fonts.Values) { font.Dispose(); }

        paint.Dispose();
        regular.Dispose();
        semiBold.Dispose();
    }

    #region | The parts of the window |

    private void DrawTopRow(float width)
    {
        Text("Video", Margin, 23, 12, SubtleText);
        DropDownBox(DropDown.Video, new SKRect(Margin, 30, Margin + 330, 30 + ControlHeight),
            model.SelectedVideo?.DisplayName ?? "No videos found");

        var left = Margin + 330 + 16;
        Text("Render path", left, 23, 12, SubtleText);
        DropDownBox(DropDown.RenderPath, new SKRect(left, 30, left + 230, 30 + ControlHeight),
            PlayerModel.RenderPaths.First(path => path.Option == model.SelectedRenderPath).Label);

        left += 230 + 16;
        List<string> lines = Wrap(model.RenderPathText, 12, width - Margin - left);

        if (lines.Count > 2) { lines.RemoveRange(2, lines.Count - 2); }

        if (model.StatisticsText.Length > 0) { lines.Add(Fit(model.StatisticsText, 12, width - Margin - left)); }

        var line = 60 - ((lines.Count - 1) * 16f);
        foreach (var text in lines) { Text(text, left, line, 12, SubtleText); line += 16; }
    }

    private void DropDownBox(DropDown which, SKRect area, string text)
    {
        Fill(area, area.Contains(pointer) && open == DropDown.None ? HoverColor : ControlColor, 4);
        Outline(area, open == which ? Accent : Hairline, 4);
        Text(Fit(text, 14, area.Width - 40), area.Left + 10, area.MidY + 5, 14, TextColor);
        Chevron(area.Right - 16, area.MidY);

        targets.Add(new Target(which.ToString(), area, _ =>
        {
            open = which;
            openAnchor = area;
            openScroll = Math.Max(0, (SelectedChoice() - 3) * ChoiceHeight);
        }));
    }

    private IReadOnlyList<string> Choices() => open == DropDown.Video
        ? model.Videos.Select(video => video.DisplayName).ToList()
        : PlayerModel.RenderPaths.Select(path => path.Label).ToList();

    private int SelectedChoice() => open == DropDown.Video
        ? model.Videos.IndexOf(model.SelectedVideo)
        : PlayerModel.RenderPaths.ToList().FindIndex(path => path.Option == model.SelectedRenderPath);

    private void Choose(int index)
    {
        if (open == DropDown.Video) { model.SelectVideo(model.Videos[index]); }
        else { model.SelectRenderPath(PlayerModel.RenderPaths[index].Option); }

        open = DropDown.None;
    }

    private void DrawChoices(float height, float width)
    {
        IReadOnlyList<string> choices = Choices();
        var wanted = (choices.Count * ChoiceHeight) + 8;
        var top = openAnchor.Bottom + 2;
        choiceArea = new SKRect(
            openAnchor.Left, top, Math.Min(openAnchor.Right, width - Margin), Math.Min(top + wanted, height - Margin));
        openScroll = Math.Clamp(openScroll, 0, Math.Max(0, wanted - choiceArea.Height));

        Fill(choiceArea, PanelColor, 4);
        Outline(choiceArea, Accent, 4);
        canvas.Save();
        canvas.ClipRect(SKRect.Inflate(choiceArea, -1, -1));

        var selected = SelectedChoice();
        for (var i = 0; i < choices.Count; i++)
        {
            SKRect row = new(choiceArea.Left + 4, choiceArea.Top + 4 + (i * ChoiceHeight) - openScroll, choiceArea.Right - 4, 0);
            row.Bottom = row.Top + ChoiceHeight;

            SKRect visible = SKRect.Intersect(row, choiceArea);
            if (visible.Height <= 1) { continue; }

            if (visible.Contains(pointer)) { Fill(row, HoverColor, 3); }

            Text(Fit(choices[i], 13, row.Width - 16), row.Left + 8, row.MidY + 5, 13, i == selected ? Accent : TextColor);
            var index = i;
            targets.Add(new Target("Choice:" + choices[i], visible, _ => Choose(index)));
        }

        canvas.Restore();
        ScrollThumb(choiceArea, wanted, openScroll, position => openScroll = position);
    }

    private void DrawLutPanel(SKRect panel)
    {
        Fill(panel, PanelColor, 4);
        Outline(panel, Hairline, 4);

        var left = panel.Left + 12;
        var width = panel.Width - 24;
        var line = panel.Top + 24;
        Text("Colour lookup tables", left, line, 14, TextColor, bold: true);
        line += 18;

        foreach (var text in Wrap(model.LutSummaryText, 11, width)) { Text(text, left, line, 11, SubtleText); line += 15; }

        foreach (var text in Wrap(model.LutPanelNote, 11, width)) { Text(text, left, line, 11, MessageColor); line += 15; }

        List<string> baked = Wrap(model.BakeStatusText, 11, width);
        var bakeTop = panel.Bottom - 10 - ControlHeight - (baked.Count * 15) - (baked.Count > 0 ? 6 : 0);
        Button("Bake chain to .cube", new SKRect(left, bakeTop, panel.Right - 12, bakeTop + ControlHeight),
            model.CanBake, () => _ = model.BakeAsync());

        var note = bakeTop + ControlHeight + 16;
        foreach (var text in baked) { Text(text, left, note, 11, SubtleText); note += 15; }

        lutArea = new SKRect(left, line - 4, panel.Right - 6, bakeTop - 10);

        if (lutArea.Height > 0) { DrawLutRows(); }
    }

    private void DrawLutRows()
    {
        var wanted = model.Luts.Count * RowHeight;
        lutScroll = Math.Clamp(lutScroll, 0, Math.Max(0, wanted - lutArea.Height));
        var enabled = model.IsLutPanelEnabled;

        canvas.Save();
        canvas.ClipRect(lutArea);

        for (var i = 0; i < model.Luts.Count; i++)
        {
            LutListItem lut = model.Luts[i];
            var top = lutArea.Top + (i * RowHeight) - lutScroll;

            if (top + RowHeight <= lutArea.Top || top >= lutArea.Bottom) { continue; }

            CheckBox(new SKRect(lutArea.Left, top + 11, lutArea.Left + 18, top + 29), lut.IsChecked, enabled);

            var textWidth = lutArea.Width - 28 - 92;
            Text(Fit(lut.Entry.DisplayName, 13, textWidth), lutArea.Left + 28, top + 18, 13, enabled ? TextColor : SubtleText);
            Text(Fit(lut.Entry.ToString(), 11, textWidth), lutArea.Left + 28, top + 33, 11, SubtleText);

            SKRect box = new(lutArea.Right - 82, top + 7, lutArea.Right - 28, top + 33);
            var isEditing = ReferenceEquals(lut, editing);
            Fill(box, enabled ? ControlColor : PanelColor, 3);
            Outline(box, isEditing ? Accent : Hairline, 3);
            var shown = isEditing ? typed : lut.PercentText;
            var shownWidth = Font(13, false).MeasureText(shown);

            if (isEditing && replaceTyped) { Fill(new SKRect(box.Right - 10 - shownWidth, box.Top + 5, box.Right - 6, box.Bottom - 5), Accent.WithAlpha(110), 0); }

            Text(shown, box.Right - 8 - shownWidth, box.MidY + 5, 13, enabled ? TextColor : SubtleText);

            if (isEditing && !replaceTyped) { Fill(new SKRect(box.Right - 7, box.Top + 5, box.Right - 6, box.Bottom - 5), TextColor, 0); }

            Text("%", lutArea.Right - 22, box.MidY + 5, 13, SubtleText);

            if (!enabled) { continue; }

            SKRect row = SKRect.Intersect(new SKRect(lutArea.Left, top, box.Left - 4, top + RowHeight), lutArea);
            SKRect visibleBox = SKRect.Intersect(box, lutArea);

            if (row.Height > 1)
            {
                targets.Add(new Target("Lut:" + lut.Entry.FileName, row, _ => lut.IsChecked = !lut.IsChecked));
            }

            if (visibleBox.Height > 1)
            {
                targets.Add(new Target("Percent:" + lut.Entry.FileName, visibleBox, _ =>
                {
                    editing = lut;
                    typed = lut.PercentText;
                    replaceTyped = true;
                }));
            }
        }

        canvas.Restore();
        ScrollThumb(lutArea, wanted, lutScroll, position => lutScroll = position);
    }

    private void DrawTransport(SKRect area)
    {
        var canPlay = model.SelectedVideo != null;
        var left = area.Left;

        foreach ((string label, Action action) in new (string, Action)[] { ("Play", model.Play), ("Pause", model.Pause), ("Stop", model.Stop) })
        {
            Button(label, new SKRect(left, area.Top, left + 82, area.Bottom), canPlay, action);
            left += 92;
        }

        Text(model.TimeText, area.Right - Font(13, false).MeasureText(model.TimeText), area.MidY + 5, 13, TextColor);

        SKRect track = new(left + 10, area.MidY - 2, area.Right - 106, area.MidY + 2);

        if (track.Width <= 0) { return; }

        var fraction = (float)Math.Clamp(model.PositionSeconds / model.DurationSeconds, 0, 1);
        var x = track.Left + (track.Width * fraction);
        Fill(track, Hairline, 2);
        Fill(new SKRect(track.Left, track.Top, x, track.Bottom), Accent, 2);
        Color(TextColor);
        canvas.DrawCircle(x, area.MidY, 8, paint);
        Color(Accent);
        canvas.DrawCircle(x, area.MidY, 5, paint);

        void SeekTo(SKPoint at) => model.Seek((at.X - track.Left) / track.Width * model.DurationSeconds);

        targets.Add(new Target("Scrub", new SKRect(track.Left - 8, area.Top, track.Right + 8, area.Bottom), SeekTo, SeekTo));
    }

    #endregion

    #region | Small pieces |

    private void Button(string label, SKRect area, bool enabled, Action action)
    {
        Fill(area, enabled && area.Contains(pointer) && open == DropDown.None ? HoverColor : ControlColor, 4);
        Outline(area, Hairline, 4);
        Text(label, area.MidX - (Font(14, false).MeasureText(label) / 2), area.MidY + 5, 14, enabled ? TextColor : SubtleText.WithAlpha(120));

        if (enabled) { targets.Add(new Target(label, area, _ => action())); }
    }

    private void CheckBox(SKRect area, bool isChecked, bool enabled)
    {
        Fill(area, isChecked ? (enabled ? Accent : Hairline) : ControlColor, 3);
        Outline(area, isChecked && enabled ? Accent : SubtleText.WithAlpha(150), 3);

        if (!isChecked) { return; }

        Stroke(enabled ? SKColors.White : SubtleText, 2);
        canvas.DrawLine(area.Left + 4, area.Top + 9, area.Left + 8, area.Top + 13, paint);
        canvas.DrawLine(area.Left + 8, area.Top + 13, area.Left + 14, area.Top + 5, paint);
    }

    private void Chevron(float x, float y)
    {
        Stroke(SubtleText, 1.5f);
        canvas.DrawLine(x - 5, y - 2, x, y + 3, paint);
        canvas.DrawLine(x, y + 3, x + 5, y - 2, paint);
    }

    private void ScrollThumb(SKRect area, float wanted, float position, Action<float> moveTo)
    {
        if (wanted <= area.Height + 1) { return; }

        var length = Math.Max(24, area.Height * area.Height / wanted);
        var travel = area.Height - length;
        var top = area.Top + (travel * position / (wanted - area.Height));
        SKRect thumb = new(area.Right - 5, top + 2, area.Right - 2, top + length - 2);
        Fill(thumb, dragging != null && thumb.Contains(pointer) ? TextColor : SubtleText.WithAlpha(150), 1.5f);

        var grabbedAt = 0f;
        targets.Add(new Target(
            "Thumb",
            new SKRect(area.Right - 10, top, area.Right, top + length),
            at => grabbedAt = at.Y - top,
            at => moveTo((at.Y - grabbedAt - area.Top) / travel * (wanted - area.Height))));
    }

    private void Color(SKColor color)
    {
        paint.Style = SKPaintStyle.Fill;
        paint.Color = color;
    }

    private void Stroke(SKColor color, float width)
    {
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = width;
        paint.Color = color;
    }

    private void Fill(SKRect area, SKColor color, float radius)
    {
        Color(color);
        canvas.DrawRoundRect(area, radius, radius, paint);
    }

    private void Outline(SKRect area, SKColor color, float radius)
    {
        Stroke(color, 1);
        canvas.DrawRoundRect(SKRect.Inflate(area, -0.5f, -0.5f), radius, radius, paint);
    }

    private void Text(string text, float x, float baseline, float size, SKColor color, bool bold = false)
    {
        Color(color);
        canvas.DrawText(text, x, baseline, SKTextAlign.Left, Font(size, bold), paint);
    }

    private SKFont Font(float size, bool bold)
    {
        if (!fonts.TryGetValue((size, bold), out SKFont font))
        {
            font = new SKFont(bold ? semiBold : regular, size) { Subpixel = true };
            fonts.Add((size, bold), font);
        }

        return font;
    }

    //The text, cut short with an ellipsis when it is wider than its place.
    private string Fit(string text, float size, float width)
    {
        SKFont font = Font(size, false);

        if (font.MeasureText(text) <= width) { return text; }

        var length = text.Length;
        while (length > 0 && font.MeasureText(text.AsSpan(0, length).ToString() + "…") > width) { length--; }

        return text[..length] + "…";
    }

    private List<string> Wrap(string text, float size, float width)
    {
        List<string> lines = [];

        if (string.IsNullOrWhiteSpace(text)) { return lines; }

        SKFont font = Font(size, false);
        var line = string.Empty;

        foreach (var word in text.Split(' '))
        {
            var longer = line.Length == 0 ? word : line + " " + word;

            if (line.Length > 0 && font.MeasureText(longer) > width)
            {
                lines.Add(Fit(line, size, width));
                longer = word;
            }

            line = longer;
        }

        lines.Add(Fit(line, size, width));
        return lines;
    }

    private static SKTypeface LoadFont(string folder, string fileName)
    {
        var path = Path.Combine(folder, fileName);
        return SKTypeface.FromFile(path) ?? throw new FileNotFoundException("The font could not be loaded.", path);
    }

    private sealed record Target(string Name, SKRect Area, Action<SKPoint> Press, Action<SKPoint> Drag = null);

    #endregion
}
