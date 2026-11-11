namespace Treemapolis.Chrome;

// what the application is, over a city of its own that builds itself, turns in the light, then goes down for the next one.
// every face of a block is a parallelogram, which is the unit rectangle under an affine transform,
// so the whole city costs a few hundred filled rectangles a frame and not one geometry.
public sealed class AboutPanel : Control
{
    private const float _minimumWidth = 470;
    private const float _titleCharacterRatio = 1.55f;
    private const float _cityHeight = 180;
    private const float _padding = 18;
    private const float _cityRadius = 4;
    private const float _iconGap = 12;
    private const float _titleHeight = 26;
    private const float _rowHeight = 20;
    private const float _rowGap = 6;
    private const float _sectionGap = 14;
    private const float _closeWidth = 88;
    private const float _closeHeight = 28;
    private const float _closeRadius = 4;
    private const float _underlineHeight = 1;

    // the plot is a unit square around the origin, seen from an angle that turns slowly, and lit by a sun that stays where it is.
    private const int _blockCount = 44;
    private const float _minimumArea = 0.004f;
    private const float _splitLow = 0.32f;
    private const float _splitHigh = 0.68f;
    private const float _blockMargin = 0.012f;
    private const float _lowestRoof = 0.05f;
    private const float _highestRoof = 0.5f;
    private const float _groundMargin = 0.07f;
    private const int _gridLines = 6;
    private const float _tilt = 0.52f;
    private const float _turnsPerSecond = 0.035f;
    private const float _plotScale = 0.74f;
    private const float _heightScale = 0.62f;
    private const float _ambient = 0.45f;
    private const float _skyLift = 0.1f;
    private const float _groundShade = 0.72f;
    private const float _gridShade = 1.35f;
    private const uint _opaque = 0xFF000000;

    // one turn of the cycle: the blocks come up one after another, the city stands, it goes back down, and the next one is laid out.
    private const float _riseSeconds = 3;
    private const float _standSeconds = 7;
    private const float _fallSeconds = 2.5f;
    private const float _emptySeconds = 0.5f;
    private const float _blockDelay = 0.035f;
    private const float _growSeconds = 0.9f;
    private const float _overshoot = 1.7f;

    private static readonly D2D_RECT_F _unit = new() { left = 0, top = 0, right = 1, bottom = 1 };

    // the title, the description and the copyright of the project file, which the build writes into the executable itself.
    private static readonly FileVersionInfo? _fileVersion = ReadFileVersion();

    // the outward direction of the wall that starts at each corner of a roof, in the order the corners are projected.
    private static readonly Vector2[] _wallNormals = [new(0, -1), new(1, 0), new(0, 1), new(-1, 0)];

    private readonly List<Block> _blocks = [];
    private readonly Comparison<Block> _byDepth;
    private HoverAnimation _closeHover;
    private HoverAnimation _linkHover;
    private bool _closeHot;
    private bool _linkHot;
    private double _cycleStart = -1;
    private int _cycle;
    private float _cos = 1;
    private float _sin;
    private D2D_RECT_F _closeBounds;
    private D2D_RECT_F _linkBounds;

    public AboutPanel()
    {
        _byDepth = (a, b) => Depth(a).CompareTo(Depth(b));
    }

    public bool IsOpen { get; private set; }
    public override bool IsInteractive => IsOpen;
    public override bool IsModal => IsOpen;

    // the address the link opens, so the shell is asked for it by the window and not from here.
    public Action<string>? LinkPressed { get; set; }

    public void Open()
    {
        IsOpen = true;
        _cycleStart = -1;
        _closeHot = false;
        _linkHot = false;
        _closeHover = default;
        _linkHover = default;
        _blocks.Clear();
    }

    public void Close()
    {
        IsOpen = false;
        _blocks.Clear();
    }

    public override bool OnMouseMove(float x, float y)
    {
        var close = IsInside(_closeBounds, x, y);
        var link = IsInside(_linkBounds, x, y);
        if (close == _closeHot && link == _linkHot)
            return false;

        _closeHot = close;
        _linkHot = link;
        return true;
    }

    public override void OnMouseLeave()
    {
        _closeHot = false;
        _linkHot = false;
    }

    public override bool OnMouseDown(float x, float y)
    {
        if (IsInside(_closeBounds, x, y))
        {
            Close();
            return true;
        }

        if (IsInside(_linkBounds, x, y))
        {
            LinkPressed?.Invoke(Res.AboutRepository);
            return true;
        }
        return Contains(x, y);
    }

    public override bool OnKeyDown(VIRTUAL_KEY key)
    {
        if (key is not (VIRTUAL_KEY.VK_ESCAPE or VIRTUAL_KEY.VK_RETURN))
            return false;

        Close();
        return true;
    }

    public void Render(IComObject<ID2D1DeviceContext> context, ChromeResources resources, in D2D_RECT_F frame, double seconds)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resources);
        if (!IsOpen)
            return;

        var scale = resources.Scale;
        var padding = _padding * scale;
        var title = _fileVersion?.FileDescription ?? Res.WindowTitle;
        var description = _fileVersion?.Comments ?? string.Empty;
        var copyright = _fileVersion?.LegalCopyright ?? string.Empty;
        var version = string.Format(CultureInfo.CurrentCulture, Res.AboutVersion, _fileVersion?.FileVersion ?? string.Empty, RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant());

        // the panel is as wide as the longest line it was given, so a description of any length is read whole.
        var longest = MathF.Max(title.Length * _titleCharacterRatio + ChromeResources.AppIconLargeSize / resources.CaptionCharacterWidth,
            Math.Max(description.Length, Math.Max(copyright.Length, Math.Max(version.Length, Res.AboutRepository.Length))));
        var width = Math.Clamp(longest * resources.CaptionCharacterWidth + 2 * padding, _minimumWidth * scale, MathF.Max(_minimumWidth * scale, frame.right - frame.left - 2 * padding));
        var height = (_cityHeight + _padding * 3 + _titleHeight + _rowHeight + _sectionGap + 2 * _rowHeight + 2 * _rowGap + _sectionGap + _closeHeight) * scale;
        var left = MathF.Round((frame.left + frame.right - width) / 2);
        var top = MathF.Round((frame.top + frame.bottom - height) / 2);
        Bounds = new D2D_RECT_F { left = left, top = top, right = left + width, bottom = top + height };
        resources.DrawMenuPanel(context, Bounds);

        var city = new D2D_RECT_F { left = left + padding, top = top + padding, right = Bounds.right - padding, bottom = top + padding + _cityHeight * scale };
        RenderCity(context, resources, city, seconds);

        var native = context.Object;
        var textLeft = left + padding;
        var rowTop = city.bottom + padding;
        var iconSize = MathF.Round(ChromeResources.AppIconLargeSize * scale);
        if (resources.AppIconLarge != null)
        {
            var destination = new D2D_RECT_F { left = textLeft, top = MathF.Round(rowTop + (_titleHeight * scale - iconSize) / 2), right = textLeft + iconSize, bottom = 0 };
            destination.bottom = destination.top + iconSize;
            context.DrawBitmap(resources.AppIconLarge, interpolationMode: D2D1_INTERPOLATION_MODE.D2D1_INTERPOLATION_MODE_HIGH_QUALITY_CUBIC, destinationRectangle: destination);
            textLeft += iconSize + _iconGap * scale;
        }

        var titleRect = new D2D_RECT_F { left = textLeft, top = rowTop, right = Bounds.right - padding, bottom = rowTop + _titleHeight * scale };
        ChromeResources.DrawText(context, title, resources.TitleFormat, titleRect, resources.TextBrush);

        var versionRect = titleRect with { top = titleRect.bottom, bottom = titleRect.bottom + _rowHeight * scale };
        ChromeResources.DrawText(context, version, resources.CaptionFormat, versionRect, resources.DimTextBrush);

        var descriptionRect = new D2D_RECT_F { left = left + padding, top = versionRect.bottom + _sectionGap * scale, right = Bounds.right - padding, bottom = 0 };
        descriptionRect.bottom = descriptionRect.top + _rowHeight * scale;
        ChromeResources.DrawText(context, description, resources.CaptionFormat, descriptionRect, resources.TextBrush);

        var creditsRect = descriptionRect with { top = descriptionRect.bottom + _rowGap * scale, bottom = descriptionRect.bottom + (_rowGap + _rowHeight) * scale };
        ChromeResources.DrawText(context, copyright, resources.CaptionFormat, creditsRect, resources.DimTextBrush);

        // the link is only as wide as its text, so the pointer finds it and nothing beside it.
        var linkWidth = MathF.Min(Res.AboutRepository.Length * resources.CaptionCharacterWidth, creditsRect.right - creditsRect.left);
        _linkBounds = new D2D_RECT_F { left = creditsRect.left, top = creditsRect.bottom + _rowGap * scale, right = creditsRect.left + linkWidth, bottom = 0 };
        _linkBounds.bottom = _linkBounds.top + _rowHeight * scale;
        if (_linkHover.Advance(_linkHot, resources.ElapsedSeconds))
        {
            resources.Animating = true;
        }

        ChromeResources.DrawText(context, Res.AboutRepository, resources.CaptionFormat, _linkBounds, resources.ThumbBrush);
        var underline = new D2D_RECT_F { left = _linkBounds.left, top = MathF.Round(_linkBounds.bottom - _rowHeight * scale / 4), right = _linkBounds.left + linkWidth * _linkHover.Opacity, bottom = 0 };
        underline.bottom = underline.top + _underlineHeight * scale;
        ChromeResources.FillFaded(context, resources.ThumbBrush, underline, _linkHover.Opacity);

        _closeBounds = new D2D_RECT_F { left = Bounds.right - padding - _closeWidth * scale, top = Bounds.bottom - padding - _closeHeight * scale, right = Bounds.right - padding, bottom = Bounds.bottom - padding };
        if (_closeHover.Advance(_closeHot, resources.ElapsedSeconds))
        {
            resources.Animating = true;
        }

        var closeRadius = _closeRadius * scale;
        native.DrawRoundedRectangle(new D2D1_ROUNDED_RECT { rect = _closeBounds, radiusX = closeRadius, radiusY = closeRadius }, resources.LineBrush.Object, 1, null);
        resources.FillHover(context, _closeBounds, _closeHover.Opacity, closeRadius);
        ChromeResources.DrawText(context, Res.AboutClose, resources.CaptionCenterFormat, _closeBounds, resources.TextBrush);
    }

    // the executable says what it is, which asks nothing of reflection and holds in a trimmed build.
    private static FileVersionInfo? ReadFileVersion()
    {
        var path = Environment.ProcessPath;
        if (path == null)
            return null;

        try
        {
            return FileVersionInfo.GetVersionInfo(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Application.TraceWarning($"'{path}' could not be read: {ex.Message}");
            return null;
        }
    }

    private unsafe void RenderCity(IComObject<ID2D1DeviceContext> context, ChromeResources resources, in D2D_RECT_F area, double seconds)
    {
        var native = context.Object;
        var brush = (ID2D1SolidColorBrush)resources.SwatchBrush.Object;
        var sky = Vector3.Lerp(resources.Palette.Sky, Vector3.One, _skyLift);
        var radius = _cityRadius * resources.Scale;
        brush.SetColor(ToColor(sky, 1));
        native.FillRoundedRectangle(new D2D1_ROUNDED_RECT { rect = area, radiusX = radius, radiusY = radius }, brush);

        var period = _riseSeconds + _standSeconds + _fallSeconds + _emptySeconds;
        if (_cycleStart < 0)
        {
            _cycleStart = seconds;
        }

        var elapsed = (float)(seconds - _cycleStart);
        if (elapsed >= period)
        {
            _cycleStart = seconds;
            elapsed = 0;
            _cycle++;
            _blocks.Clear();
        }

        if (_blocks.Count == 0)
        {
            Build(new Random(_cycle));
        }

        // the view turns without pause while the sun stays put, so every side of the city lights up in its turn.
        var angle = (float)(seconds * _turnsPerSecond % 1) * MathF.Tau;
        _cos = MathF.Cos(angle);
        _sin = MathF.Sin(angle);
        var center = new D2D_POINT_2F((area.left + area.right) / 2, (area.top + area.bottom) / 2);
        var side = MathF.Min(area.right - area.left, (area.bottom - area.top) / _tilt) * _plotScale;
        var sun = Vector3.Normalize(new Vector3(0.5f, -0.7f, 0.5f));

        native.PushAxisAlignedClip(area, D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);
        var edge = 0.5f + _groundMargin;
        brush.SetColor(ToColor(sky * _groundShade, 1));
        FillFace(native, brush, Project(-edge, -edge, 0), Project(edge, -edge, 0), Project(-edge, edge, 0));
        brush.SetColor(ToColor(sky * _gridShade, 1));
        for (var i = 1; i < _gridLines; i++)
        {
            var offset = -0.5f + (float)i / _gridLines;
            native.DrawLine(Project(offset, -0.5f, 0), Project(offset, 0.5f, 0), brush, 1, null);
            native.DrawLine(Project(-0.5f, offset, 0), Project(0.5f, offset, 0), brush, 1, null);
        }

        // farthest first, so whatever stands in front of a block is drawn over it.
        _blocks.Sort(_byDepth);
        var corners = stackalloc D2D_POINT_2F[4];
        for (var i = 0; i < _blocks.Count; i++)
        {
            var block = _blocks[i];
            var roof = block.Height * Grown(block.Order, elapsed);
            if (roof <= 0)
                continue;

            corners[0] = Project(block.X0, block.Y0, roof);
            corners[1] = Project(block.X1, block.Y0, roof);
            corners[2] = Project(block.X1, block.Y1, roof);
            corners[3] = Project(block.X0, block.Y1, roof);
            var fall = roof * _heightScale * side;
            for (var wall = 0; wall < _wallNormals.Length; wall++)
            {
                // only the two walls turned towards the eye are drawn, the others are behind the block.
                var normal = _wallNormals[wall];
                if (normal.X * _sin + normal.Y * _cos <= 0)
                    continue;

                var top = corners[wall];
                brush.SetColor(ToColor(block.Color * Light(new Vector3(normal, 0)), 1));
                FillFace(native, brush, top, corners[(wall + 1) % 4], new D2D_POINT_2F(top.x, top.y + fall));
            }

            brush.SetColor(ToColor(block.Color * Light(Vector3.UnitZ), 1));
            FillFace(native, brush, corners[0], corners[1], corners[3]);
        }
        native.PopAxisAlignedClip();
        resources.Animating = true;

        D2D_POINT_2F Project(float x, float y, float z) => new(
            center.x + (x * _cos - y * _sin) * side,
            center.y + (x * _sin + y * _cos) * side * _tilt - z * side * _heightScale);

        float Light(Vector3 normal)
        {
            var turned = new Vector3(normal.X * _cos - normal.Y * _sin, normal.X * _sin + normal.Y * _cos, normal.Z);
            return _ambient + (1 - _ambient) * MathF.Max(0, Vector3.Dot(turned, sun));
        }
    }

    private float Depth(Block block) => (block.X0 + block.X1) / 2 * _sin + (block.Y0 + block.Y1) / 2 * _cos;

    // a block grows once its turn has come, a little past its roof and back down to it, the way the map settles.
    private static float Grown(int order, float elapsed)
    {
        var start = order * _blockDelay;
        var falling = elapsed - (_riseSeconds + _standSeconds);
        if (falling > 0)
            return 1 - Smooth(Math.Clamp((falling - start) / _growSeconds, 0, 1));

        if (elapsed < start)
            return 0;

        var progress = Math.Clamp((elapsed - start) / _growSeconds, 0, 1);
        var back = progress - 1;
        return 1 + (_overshoot + 1) * back * back * back + _overshoot * back * back;
    }

    private static float Smooth(float progress) => progress * progress * (3 - 2 * progress);

    // the plot is cut in two again and again, the biggest piece first, until what is left is the size of a block.
    private void Build(Random random)
    {
        var plots = new List<Block> { new() { X0 = -0.5f, Y0 = -0.5f, X1 = 0.5f, Y1 = 0.5f } };
        while (plots.Count < _blockCount)
        {
            var index = 0;
            var largest = 0f;
            for (var i = 0; i < plots.Count; i++)
            {
                var area = (plots[i].X1 - plots[i].X0) * (plots[i].Y1 - plots[i].Y0);
                if (area > largest)
                {
                    largest = area;
                    index = i;
                }
            }

            if (largest < _minimumArea)
                break;

            var plot = plots[index];
            var ratio = _splitLow + (float)random.NextDouble() * (_splitHigh - _splitLow);
            plots.RemoveAt(index);
            if (plot.X1 - plot.X0 >= plot.Y1 - plot.Y0)
            {
                var x = plot.X0 + (plot.X1 - plot.X0) * ratio;
                plots.Add(plot with { X1 = x });
                plots.Add(plot with { X0 = x });
            }
            else
            {
                var y = plot.Y0 + (plot.Y1 - plot.Y0) * ratio;
                plots.Add(plot with { Y1 = y });
                plots.Add(plot with { Y0 = y });
            }
        }

        // the colors of the map itself, so the city is read the same way as the one behind the panel.
        var legend = TreemapLayout.GetLegend(ColorMode.Type);
        for (var i = 0; i < plots.Count; i++)
        {
            var plot = plots[i];
            var tall = (float)random.NextDouble();
            var color = new D3DCOLORVALUE(legend[random.Next(legend.Count)].Color | _opaque);
            _blocks.Add(plot with
            {
                X0 = plot.X0 + _blockMargin,
                Y0 = plot.Y0 + _blockMargin,
                X1 = plot.X1 - _blockMargin,
                Y1 = plot.Y1 - _blockMargin,
                Height = _lowestRoof + (_highestRoof - _lowestRoof) * tall * tall,
                Color = new Vector3(color.r, color.g, color.b),
                Order = i,
            });
        }
    }

    // the three corners are enough for a parallelogram, which is what the unit rectangle becomes under this transform.
    private static void FillFace(ID2D1DeviceContext context, ID2D1SolidColorBrush brush, D2D_POINT_2F origin, D2D_POINT_2F alongX, D2D_POINT_2F alongY)
    {
        context.SetTransform(new Matrix3x2(alongX.x - origin.x, alongX.y - origin.y, alongY.x - origin.x, alongY.y - origin.y, origin.x, origin.y));
        context.FillRectangle(_unit, brush);
        context.SetTransform(D2D_MATRIX_3X2_F.Identity());
    }

    private static D3DCOLORVALUE ToColor(Vector3 color, float alpha) => new() { r = color.X, g = color.Y, b = color.Z, a = alpha };

    private static bool IsInside(in D2D_RECT_F rect, float x, float y) => x >= rect.left && x < rect.right && y >= rect.top && y < rect.bottom;

    private readonly record struct Block
    {
        public float X0 { get; init; }
        public float Y0 { get; init; }
        public float X1 { get; init; }
        public float Y1 { get; init; }
        public float Height { get; init; }
        public Vector3 Color { get; init; }
        public int Order { get; init; }
    }
}
