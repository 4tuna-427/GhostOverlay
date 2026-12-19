using System.Drawing;
using System.Windows.Forms;

namespace GhostOverlay;

/// <summary>
/// クリップした画面領域の静止画を最前面に表示する軽量オーバーレイウィンドウ。
/// 左ドラッグで移動、右クリックまたは中クリックで閉じる。
/// </summary>
public sealed class ClipOverlayForm : Form
{
    private readonly Bitmap _image;
    private bool _isDragging;
    private Point _dragOffset;

    public ClipOverlayForm(Bitmap image, Point screenLocation)
    {
        _image = image;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Location = screenLocation;
        ClientSize = image.Size;
        TopMost = true;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        Cursor = Cursors.SizeAll;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.DrawImageUnscaled(_image, 0, 0);

        using var borderPen = new Pen(Color.DeepSkyBlue, 1f);
        e.Graphics.DrawRectangle(borderPen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button is MouseButtons.Right or MouseButtons.Middle)
        {
            Close();
            return;
        }

        if (e.Button == MouseButtons.Left)
        {
            _isDragging = true;
            _dragOffset = e.Location;
        }

        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_isDragging)
        {
            Location = new Point(
                Location.X + (e.X - _dragOffset.X),
                Location.Y + (e.Y - _dragOffset.Y)
            );
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            _isDragging = false;
        }
        base.OnMouseUp(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _image.Dispose();
        }
        base.Dispose(disposing);
    }
}
