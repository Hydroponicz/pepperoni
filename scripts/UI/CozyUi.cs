using Godot;

namespace Pepperoni;

/// <summary>Small factory for the game's cozy UI widgets, so every screen looks the same.</summary>
public static class CozyUi
{
    public static readonly Color Cream = new(1f, 0.95f, 0.86f);
    public static readonly Color Paper = new(0.98f, 0.92f, 0.80f);
    public static readonly Color Ink = new(0.24f, 0.15f, 0.11f);
    public static readonly Color Soft = new(0.45f, 0.34f, 0.28f);
    public static readonly Color Tomato = new(0.74f, 0.24f, 0.16f);
    public static readonly Color Basil = new(0.38f, 0.55f, 0.34f);
    public static readonly Color Crust = new(0.80f, 0.55f, 0.28f);
    public static readonly Color Plum = new(0.45f, 0.36f, 0.42f);

    public static Button Button(string text, Color color, int height = 44, bool toggle = false, int minWidth = 0)
    {
        var b = new Button
        {
            Text = text,
            ToggleMode = toggle,
            FocusMode = Control.FocusModeEnum.None, // keyboard shortcuts keep working
            CustomMinimumSize = new Vector2(minWidth > 0 ? minWidth : (height > 45 ? 140 : 100), height),
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
        };
        b.AddThemeStyleboxOverride("normal", Box(Cream, color.Darkened(0.2f), 3));
        b.AddThemeStyleboxOverride("hover", Box(Cream.Lerp(color, 0.25f), color.Darkened(0.2f), 3));
        b.AddThemeStyleboxOverride("pressed", Box(color, color.Darkened(0.45f), 4));
        b.AddThemeStyleboxOverride("hover_pressed", Box(color.Lightened(0.08f), color.Darkened(0.45f), 4));
        b.AddThemeStyleboxOverride("disabled", Box(new Color(0.85f, 0.80f, 0.74f), new Color(0.7f, 0.64f, 0.58f), 3));
        b.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        b.AddThemeColorOverride("font_color", Ink);
        b.AddThemeColorOverride("font_hover_color", Ink);
        b.AddThemeColorOverride("font_pressed_color", Cream);
        b.AddThemeColorOverride("font_hover_pressed_color", Cream);
        b.AddThemeColorOverride("font_disabled_color", new Color(0.55f, 0.48f, 0.42f));
        b.AddThemeFontSizeOverride("font_size", height > 45 ? 19 : 16);
        return b;
    }

    public static StyleBoxFlat Box(Color bg, Color border, int borderWidth, int radius = 16, int margin = 10)
    {
        var s = new StyleBoxFlat { BgColor = bg, BorderColor = border, ShadowColor = new Color(0f, 0f, 0f, 0.25f), ShadowSize = 4 };
        s.SetBorderWidthAll(borderWidth);
        s.SetCornerRadiusAll(radius);
        s.SetContentMarginAll(margin);
        return s;
    }

    public static PanelContainer Card(Color? bg = null, int margin = 14)
    {
        var p = new PanelContainer();
        p.AddThemeStyleboxOverride("panel", Box(bg ?? Paper, new Color(0.62f, 0.45f, 0.32f), 3, 18, margin));
        return p;
    }

    public static Label Label(string text, int size = 17, Color? color = null, bool outline = false)
    {
        var l = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color ?? Ink);
        if (outline)
        {
            l.AddThemeColorOverride("font_outline_color", new Color(0.22f, 0.13f, 0.10f));
            l.AddThemeConstantOverride("outline_size", 8);
        }
        return l;
    }

    public static ProgressBar Bar(Color fill, float width = 160, float height = 16)
    {
        var bar = new ProgressBar
        {
            MinValue = 0, MaxValue = 1, Step = 0.001, ShowPercentage = false,
            CustomMinimumSize = new Vector2(width, height),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        bar.AddThemeStyleboxOverride("background", Box(new Color(0.88f, 0.80f, 0.70f), new Color(0.62f, 0.45f, 0.32f), 2, 8, 0));
        bar.AddThemeStyleboxOverride("fill", Box(fill, fill.Darkened(0.3f), 2, 8, 0));
        return bar;
    }

    public static HBoxContainer Row(int separation = 10, bool center = false)
    {
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        if (center) row.Alignment = BoxContainer.AlignmentMode.Center;
        row.AddThemeConstantOverride("separation", separation);
        return row;
    }

    public static VBoxContainer Column(int separation = 10)
    {
        var col = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        col.AddThemeConstantOverride("separation", separation);
        return col;
    }

    public static Control Spacer(float w = 0, float h = 0, bool expand = false)
    {
        var c = new Control { CustomMinimumSize = new Vector2(w, h), MouseFilter = Control.MouseFilterEnum.Ignore };
        if (expand) c.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        return c;
    }

    public static void Clear(Node n)
    {
        foreach (Node child in n.GetChildren())
        {
            n.RemoveChild(child);
            child.QueueFree();
        }
    }
}
