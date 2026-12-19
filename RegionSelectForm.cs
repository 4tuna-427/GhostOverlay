using System.Drawing;
using System.Windows.Forms;

namespace GhostOverlay;

/// <summary>
/// 画面全体を覆う半透明オーバーレイを表示し、ドラッグで矩形領域を選択するフォーム。
/// </summary>
public sealed class RegionSelectForm : Form
{
    private const int MIN_SELECTION_SIZE = 8;

    private bool _isDragging;
    private Point _startPoint;
    private Rectangle _selectionRect;

    public Rectangle SelectedRegion { get; private set; }

    public RegionSelectForm()
    {
        var virtualScreen = SystemInformation.VirtualScreen;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Location = virtualScreen.Location;
        Size = virtualScreen.Size;
        TopMost = true;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        BackColor = Color.Black;
        Opacity = 0.35;
        Cursor = Cursors.Cross;
        KeyPreview = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            DialogResult = DialogResult.Cancel;
            Close();
            return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right)
        {
            DialogResult = DialogResult.Cancel;
            Close();
            return;
        }

        if (e.Button == MouseButtons.Left)
        {
            _isDragging = true;
            _startPoint = e.Location;
            _selectionRect = new Rectangle(e.Location, Size.Empty);
            Invalidate();
        }

        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_isDragging)
        {
            _selectionRect = GetNormalizedRectangle(_startPoint, e.Location);
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_isDragging && e.Button == MouseButtons.Left)
        {
            _isDragging = false;
            _selectionRect = GetNormalizedRectangle(_startPoint, e.Location);

            if (_selectionRect.Width >= MIN_SELECTION_SIZE && _selectionRect.Height >= MIN_SELECTION_SIZE)
            {
                var screenTopLeft = PointToScreen(_selectionRect.Location);
                SelectedRegion = new Rectangle(screenTopLeft, _selectionRect.Size);
                DialogResult = DialogResult.OK;
            }
            else
            {
                DialogResult = DialogResult.Cancel;
            }

            Close();
            return;
        }

        base.OnMouseUp(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        if (_selectionRect.Width > 0 && _selectionRect.Height > 0)
        {
            using var fillBrush = new SolidBrush(Color.FromArgb(60, 0, 180, 255));
            using var borderPen = new Pen(Color.DeepSkyBlue, 2f);
            e.Graphics.FillRectangle(fillBrush, _selectionRect);
            e.Graphics.DrawRectangle(borderPen, _selectionRect);
        }
    }

    private static Rectangle GetNormalizedRectangle(Point p1, Point p2)
    {
        int x = Math.Min(p1.X, p2.X);
        int y = Math.Min(p1.Y, p2.Y);
        int width = Math.Abs(p1.X - p2.X);
        int height = Math.Abs(p1.Y - p2.Y);
        return new Rectangle(x, y, width, height);
    }
}
