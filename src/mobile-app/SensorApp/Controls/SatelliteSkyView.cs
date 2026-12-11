using SensorApp.Core.Protocol;

namespace SensorApp.Controls;

public sealed class SatelliteSkyView : GraphicsView
{
    public static readonly BindableProperty SnapshotProperty = BindableProperty.Create(nameof(Snapshot), typeof(SatelliteSnapshot),
        typeof(SatelliteSkyView), null, propertyChanged: Redraw);
    public static readonly BindableProperty EmptyTextProperty = BindableProperty.Create(nameof(EmptyText), typeof(string),
        typeof(SatelliteSkyView), "Aștept date sateliți", propertyChanged: Redraw);

    public SatelliteSnapshot? Snapshot { get => (SatelliteSnapshot?)GetValue(SnapshotProperty); set => SetValue(SnapshotProperty, value); }
    public string EmptyText { get => (string)GetValue(EmptyTextProperty); set => SetValue(EmptyTextProperty, value); }
    public SatelliteSkyView() { HeightRequest = 280; Drawable = new SkyDrawable(this); }
    private static void Redraw(BindableObject view, object oldValue, object newValue) => ((SatelliteSkyView)view).Invalidate();

    private sealed class SkyDrawable(SatelliteSkyView view) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF bounds)
        {
            canvas.Antialias = true;
            float cx = bounds.Width / 2, cy = bounds.Height / 2;
            float radius = Math.Min(bounds.Width, bounds.Height) / 2 - 28;
            if (radius <= 0) return;
            var line = Color.FromArgb("#DFE7F2");
            var blue = Color.FromArgb("#2563EB");
            canvas.FillColor = Color.FromArgb("#FBFDFF");
            canvas.FillCircle(cx, cy, radius);
            canvas.StrokeSize = 1;
            canvas.StrokeColor = line;
            for (int ring = 1; ring <= 3; ring++) canvas.DrawCircle(cx, cy, radius * ring / 3);
            for (int angle = 0; angle < 180; angle += 45)
            {
                double rad = angle * Math.PI / 180;
                float x = radius * (float)Math.Sin(rad), y = radius * (float)Math.Cos(rad);
                canvas.DrawLine(cx - x, cy - y, cx + x, cy + y);
            }
            canvas.FontColor = Color.FromArgb("#64748B");
            canvas.FontSize = 11;
            void Text(string text, float x, float y, float width = 28, float height = 20) =>
                canvas.DrawString(text, x - width / 2, y - height / 2, width, height, HorizontalAlignment.Center, VerticalAlignment.Center);
            Text("N", cx, cy - radius - 15);
            Text("E", cx + radius + 15, cy);
            Text("S", cx, cy + radius + 15);
            Text("V", cx - radius - 15, cy);

            int drawn = 0;
            if (view.Snapshot is { IsValid: true } sky)
            {
                foreach (var satellite in sky.Satellites)
                {
                    if (GeoGeometry.ProjectSatellite(satellite) is not { } point) continue;
                    float x = cx + (float)point.X * radius, y = cy + (float)point.Y * radius;
                    bool used = satellite.UsedInFix == true;
                    canvas.FillColor = used ? blue : Color.FromArgb("#F1F5F9");
                    canvas.StrokeColor = used ? blue : Color.FromArgb("#94A3B8");
                    canvas.StrokeSize = 1.3f;
                    canvas.FillCircle(x, y, 10);
                    canvas.DrawCircle(x, y, 10);
                    canvas.FontColor = used ? Colors.White : Color.FromArgb("#475569");
                    canvas.FontSize = 9;
                    Text(satellite.Id.ToString("00"), x, y, 24);
                    drawn++;
                }
            }
            canvas.FillColor = Color.FromArgb("#0F172A");
            canvas.FillCircle(cx, cy, 3);
            if (drawn == 0)
            {
                canvas.FontColor = Color.FromArgb("#64748B");
                canvas.FontSize = 12;
                string text = view.Snapshot is { IsValid: true } current
                    ? current.VisibleCount == 0 ? "Fără sateliți vizibili" : "Unghiuri indisponibile"
                    : view.EmptyText;
                Text(text, cx, cy + 25, radius * 2 - 20, 38);
            }
        }
    }
}
