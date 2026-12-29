using BLVideoForge.Core;
using BLVideoForge.Localization;

namespace BLVideoForge.UI;

internal sealed class AboutForm : Form
{
    private readonly Font _titleFont = new("Segoe UI", 16F, FontStyle.Bold);
    private readonly Font _detailsFont = new("Segoe UI", 9F, FontStyle.Bold);
    private readonly Font _normalFont = new("Segoe UI", 9F);
    private readonly Font _headingFont = new("Segoe UI", 9F, FontStyle.Bold);

    public AboutForm()
    {
        Text = Localizer.Get("About.Title");
        ClientSize = new Size(650, 580);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;
        AutoScaleMode = AutoScaleMode.Dpi;

        var title = new Label
        {
            Text = $"{AppMetadata.ProductName} {AppMetadata.Version}",
            Font = _titleFont,
            Location = new Point(22, 18),
            Size = new Size(605, 32)
        };

        var subtitle = new Label
        {
            Text = Localizer.Get("About.Subtitle"),
            ForeColor = Color.DimGray,
            Location = new Point(24, 54),
            Size = new Size(600, 24)
        };

        var details = new Label
        {
            Text = string.Join(
                Environment.NewLine,
                Localizer.Format("About.Author", AppMetadata.Author),
                Localizer.Format("About.Version", AppMetadata.Version, AppMetadata.ReleaseYear),
                Localizer.Format("About.Copyright", AppMetadata.ReleaseYear, AppMetadata.Author)),
            Font = _detailsFont,
            Location = new Point(24, 88),
            Size = new Size(600, 58)
        };

        var description = new RichTextBox
        {
            Location = new Point(24, 155),
            Size = new Size(602, 365),
            ReadOnly = true,
            ScrollBars = RichTextBoxScrollBars.Vertical,
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            DetectUrls = false,
            TabStop = false
        };
        PopulateDescription(description);

        var closeButton = new Button
        {
            Text = Localizer.Get("About.Close"),
            DialogResult = DialogResult.OK,
            Location = new Point(506, 535),
            Size = new Size(120, 30)
        };

        Controls.AddRange(new Control[] { title, subtitle, details, description, closeButton });
        AcceptButton = closeButton;
        CancelButton = closeButton;
    }

    private void PopulateDescription(RichTextBox box)
    {
        AddLine(box, Localizer.Get("About.FeaturesHeading"), _headingFont, Color.FromArgb(45, 45, 45), blankAfter: true);
        for (var index = 1; index <= 9; index++)
        {
            AddLine(box, "•  " + Localizer.Get("About.Feature" + index), _normalFont, Color.Black, indent: 8);
        }

        AddLine(box, string.Empty, _normalFont);
        AddLine(box, Localizer.Get("About.HotkeysHeading"), _headingFont, Color.FromArgb(45, 45, 45), blankAfter: true);
        for (var index = 1; index <= 6; index++)
        {
            AddLine(box, Localizer.Get("About.Hotkey" + index), _normalFont, Color.Black, indent: 8);
        }

        AddLine(box, string.Empty, _normalFont);
        AddLine(box, Localizer.Get("About.ComponentsHeading"), _headingFont, Color.FromArgb(45, 45, 45), blankAfter: true);
        AddLine(
            box,
            Localizer.Format("About.ComponentsText", AppMetadata.ProductName),
            _normalFont,
            Color.Black,
            indent: 8);

        box.SelectionStart = 0;
        box.SelectionLength = 0;
        box.ScrollToCaret();
    }

    private static void AddLine(
        RichTextBox box,
        string text,
        Font font,
        Color color = default,
        int indent = 0,
        bool blankAfter = false)
    {
        box.SelectionStart = box.TextLength;
        box.SelectionLength = 0;
        box.SelectionFont = font;
        box.SelectionColor = color == default ? Color.Black : color;
        box.SelectionIndent = indent;
        box.AppendText(text + "\r\n");
        box.SelectionIndent = 0;
        if (blankAfter)
        {
            box.AppendText("\r\n");
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (!disposing)
        {
            base.Dispose(false);
            return;
        }

        base.Dispose(true);
        _titleFont.Dispose();
        _detailsFont.Dispose();
        _normalFont.Dispose();
        _headingFont.Dispose();
    }
}
