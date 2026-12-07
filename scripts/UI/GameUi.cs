using Godot;
using System;
using System.Collections.Generic;

namespace Pepperoni;

public enum Station { Shop, Dough, Proofing, Pizza, Counter }

/// <summary>
/// The shop's screens. The 3D pizza board is always behind; the other
/// stations open as a paper "card" over it. Panels rebuild when the game
/// state changes; progress bars and timers update every frame via _live.
/// </summary>
public partial class GameUi : CanvasLayer
{
    public GameState Game { get; set; }
    public CustomerManager Customers { get; set; }
    public KitchenController Kitchen { get; set; }
    public Pizza Pizza { get; set; }

    private Station _station = Station.Pizza;
    private readonly Dictionary<Station, Button> _tabs = new();
    private Control _dim, _modalDim;
    private PanelContainer _panel;
    private Label _panelTitle, _clock, _money, _rating;
    private Button _openBtn, _speedBtn, _endDayBtn;
    private VBoxContainer _content, _toasts;
    private CenterContainer _modal;
    private readonly List<Action> _live = new();
    private bool _rebuild;
    private bool _kneadUi;
    private float _hydration = 65f;
    private Vector2 _blobOffset, _blobSquash = Vector2.One;

    public override void _Ready()
    {
        Layer = 3;
        _dim = new ColorRect { Color = new Color(0.10f, 0.06f, 0.05f, 0.45f), MouseFilter = Control.MouseFilterEnum.Stop };
        AddChild(_dim);
        _dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);

        BuildPanel();
        BuildTopBar();

        _toasts = CozyUi.Column(8);
        AddChild(_toasts);
        _toasts.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
        _toasts.OffsetLeft = -430;
        _toasts.OffsetRight = -16;
        _toasts.OffsetTop = 84;

        _modalDim = new ColorRect { Color = new Color(0.10f, 0.06f, 0.05f, 0.55f), MouseFilter = Control.MouseFilterEnum.Stop, Visible = false };
        AddChild(_modalDim);
        _modalDim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _modal = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        AddChild(_modal);
        _modal.SetAnchorsPreset(Control.LayoutPreset.FullRect);

        Game.Changed += () => _rebuild = true;
        Game.Toast += ShowToast;
        Game.DayEnded += ShowDaySummary;
        Kitchen.SlicedPizza += ShowReport;
        Kitchen.OpenStation = ShowStation;

        ShowStation(Station.Pizza);
        ShowToast("Welcome to your pizza shop! Two dough balls are ready on the Proofing shelf.");
    }

    public override void _Process(double delta)
    {
        UpdateTopBar();
        if (_rebuild && !(_station == Station.Dough && _kneadUi && Game.MixingBatch != null))
        {
            _rebuild = false;
            Rebuild();
        }
        foreach (var a in _live) a();
    }

    // ------------------------------------------------------------------
    // Layout
    // ------------------------------------------------------------------

    private void BuildTopBar()
    {
        var bar = CozyUi.Card(new Color(0.98f, 0.92f, 0.80f, 0.97f), 8);
        AddChild(bar);
        bar.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        bar.OffsetLeft = 12;
        bar.OffsetRight = -12;
        bar.OffsetTop = 10;

        var row = CozyUi.Row(12);
        bar.AddChild(row);
        _clock = CozyUi.Label("", 19);
        _clock.CustomMinimumSize = new Vector2(150, 0);
        _money = CozyUi.Label("", 21, new Color(0.25f, 0.45f, 0.22f));
        _money.CustomMinimumSize = new Vector2(110, 0);
        _rating = CozyUi.Label("", 16, CozyUi.Soft);
        row.AddChild(_clock);
        row.AddChild(_money);
        row.AddChild(_rating);
        row.AddChild(CozyUi.Spacer(expand: true));

        var group = new ButtonGroup();
        AddTab(row, group, Station.Shop, "Shop", CozyUi.Plum);
        AddTab(row, group, Station.Dough, "Dough", CozyUi.Crust);
        AddTab(row, group, Station.Proofing, "Proofing", CozyUi.Crust);
        AddTab(row, group, Station.Pizza, "Pizza", CozyUi.Tomato);
        AddTab(row, group, Station.Counter, "Counter", CozyUi.Basil);
        row.AddChild(CozyUi.Spacer(expand: true));

        _openBtn = CozyUi.Button("Open shop", CozyUi.Basil, 40, minWidth: 150);
        _openBtn.Pressed += () => Game.SetOpen(!Game.Open);
        _speedBtn = CozyUi.Button("Speed 1x", CozyUi.Plum, 40, minWidth: 100);
        _speedBtn.Pressed += () => Game.Speed = Game.Speed >= 4f ? 1f : Game.Speed * 2f;
        _endDayBtn = CozyUi.Button("End day", CozyUi.Plum, 40, minWidth: 100);
        _endDayBtn.Pressed += Game.EndDay;
        row.AddChild(_openBtn);
        row.AddChild(_speedBtn);
        row.AddChild(_endDayBtn);
    }

    private void AddTab(HBoxContainer row, ButtonGroup group, Station station, string text, Color color)
    {
        var b = CozyUi.Button(text, color, 40, toggle: true, minWidth: 110);
        b.ButtonGroup = group;
        b.Pressed += () => ShowStation(station);
        _tabs[station] = b;
        row.AddChild(b);
    }

    private void BuildPanel()
    {
        _panel = CozyUi.Card(null, 20);
        AddChild(_panel);
        _panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center);
        _panel.OffsetLeft = -440;
        _panel.OffsetRight = 440;
        _panel.OffsetTop = -270;
        _panel.OffsetBottom = 300;

        var col = CozyUi.Column(12);
        _panel.AddChild(col);
        var head = CozyUi.Row();
        col.AddChild(head);
        _panelTitle = CozyUi.Label("", 26);
        head.AddChild(_panelTitle);
        head.AddChild(CozyUi.Spacer(expand: true));
        var back = CozyUi.Button("Back to the pizza", CozyUi.Tomato, 38, minWidth: 170);
        back.Pressed += () => ShowStation(Station.Pizza);
        head.AddChild(back);

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        col.AddChild(scroll);
        _content = CozyUi.Column(10);
        _content.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(_content);
    }

    public void ShowStation(Station station)
    {
        _station = station;
        foreach (var (s, b) in _tabs) b.SetPressedNoSignal(s == station);
        bool board = station == Station.Pizza;
        Kitchen.Active = board;
        _dim.Visible = !board;
        _panel.Visible = !board;
        Rebuild();
    }

    private void Rebuild()
    {
        _live.Clear();
        _kneadUi = false;
        CozyUi.Clear(_content);
        switch (_station)
        {
            case Station.Shop: BuildShop(); break;
            case Station.Dough: BuildDough(); break;
            case Station.Proofing: BuildProofing(); break;
            case Station.Counter: BuildCounter(); break;
        }
    }

    private void UpdateTopBar()
    {
        _clock.Text = $"Day {Game.Day}  ·  {Game.ClockText}";
        _money.Text = $"${Game.Money:0.00}";
        _rating.Text = $"Rating {Game.Reputation:0.0}/5";
        bool afterHours = Game.Minute >= GameState.ClosingTime;
        _openBtn.Text = Game.Open ? "Close shop" : afterHours ? "Closed for today" : "Open shop";
        _openBtn.Disabled = !Game.Open && afterHours;
        _speedBtn.Text = $"Speed {Game.Speed:0}x";
        _endDayBtn.Disabled = Game.Open || Game.Paused;

        int ready = 0;
        foreach (var b in Game.Shelf) if (b.Proof >= 0.75f && b.Proof < 1.5f) ready++;
        _tabs[Station.Proofing].Text = ready > 0 ? $"Proofing ({ready} ready)" : "Proofing";
        _tabs[Station.Counter].Text = Customers.Queue.Count > 0 ? $"Counter ({Customers.Queue.Count} waiting)" : "Counter";
        _tabs[Station.Proofing].CustomMinimumSize = new Vector2(ready > 0 ? 170 : 110, 40);
        _tabs[Station.Counter].CustomMinimumSize = new Vector2(Customers.Queue.Count > 0 ? 190 : 110, 40);
    }

    // ------------------------------------------------------------------
    // Shop
    // ------------------------------------------------------------------

    private void BuildShop()
    {
        _panelTitle.Text = "Order ingredients";
        _content.AddChild(CozyUi.Label($"Your supplier delivers {GameState.DeliveryMinutes} minutes after you order.", 16, CozyUi.Soft));

        foreach (var item in Game.Catalog.Items)
        {
            var row = CozyUi.Row(14);
            var name = CozyUi.Label(item.Name, 18);
            name.CustomMinimumSize = new Vector2(170, 0);
            var have = CozyUi.Label($"Have {Game.Catalog.Amount(item.Id, Game.Have(item.Id))}", 16, CozyUi.Soft);
            have.CustomMinimumSize = new Vector2(150, 0);
            var pack = CozyUi.Label(item.PackLabel, 16, CozyUi.Soft);
            pack.CustomMinimumSize = new Vector2(150, 0);
            var buy = CozyUi.Button($"Buy  ${item.PackPrice:0.00}", CozyUi.Basil, 38, minWidth: 140);
            buy.Disabled = Game.Money < item.PackPrice;
            string id = item.Id;
            buy.Pressed += () => Game.Buy(id);
            row.AddChild(name);
            row.AddChild(have);
            row.AddChild(pack);
            row.AddChild(CozyUi.Spacer(expand: true));
            row.AddChild(buy);
            _content.AddChild(row);
        }

        if (Game.Deliveries.Count > 0)
        {
            _content.AddChild(CozyUi.Spacer(0, 6));
            _content.AddChild(CozyUi.Label("On the way", 20));
            foreach (var d in Game.Deliveries)
            {
                var label = CozyUi.Label("", 16, CozyUi.Soft);
                var delivery = d;
                _live.Add(() =>
                {
                    int mins = Mathf.Max(0, Mathf.CeilToInt((float)(delivery.ArrivesAt - Game.Now)));
                    label.Text = $"{Game.Catalog.ById[delivery.ItemId].Name}: arrives in {mins} min";
                });
                _content.AddChild(label);
            }
        }
    }

    // ------------------------------------------------------------------
    // Dough
    // ------------------------------------------------------------------

    private void BuildDough()
    {
        _panelTitle.Text = "Make dough";
        var batch = Game.MixingBatch;
        if (batch == null) BuildMixing();
        else BuildKneading(batch);
    }

    private void BuildMixing()
    {
        _content.AddChild(CozyUi.Label(
            $"One batch makes {Recipe.BallsPerBatch} dough balls: {Recipe.FlourG:0} g flour, water, {Recipe.SaltG:0} g salt and {Recipe.YeastG:0} g yeast.", 17));
        var pantry = $"In the pantry: flour {Game.Catalog.Amount(Catalog.Flour, Game.Have(Catalog.Flour))}, " +
                     $"salt {Game.Catalog.Amount(Catalog.Salt, Game.Have(Catalog.Salt))}, " +
                     $"yeast {Game.Catalog.Amount(Catalog.Yeast, Game.Have(Catalog.Yeast))}.";
        _content.AddChild(CozyUi.Label(pantry, 16, CozyUi.Soft));

        var waterRow = CozyUi.Row(14);
        waterRow.AddChild(CozyUi.Label("Water", 18));
        var slider = new HSlider { MinValue = 58, MaxValue = 75, Step = 1, Value = _hydration, CustomMinimumSize = new Vector2(280, 28) };
        slider.ValueChanged += v => _hydration = (float)v;
        waterRow.AddChild(slider);
        var waterInfo = CozyUi.Label("", 16, CozyUi.Soft);
        waterRow.AddChild(waterInfo);
        _content.AddChild(waterRow);
        _live.Add(() =>
        {
            string feel = _hydration switch
            {
                < 62f => "firm and easy to shape, chewier crust",
                < 68f => "balanced, the classic choice",
                < 72f => "soft and airy, puffier crust",
                _ => "very wet: stretchy but slumps easily",
            };
            waterInfo.Text = $"{_hydration:0}%  ({Recipe.FlourG * _hydration / 100f:0} g)  {feel}";
        });

        var mix = CozyUi.Button("Mix the ingredients", CozyUi.Crust, 50, minWidth: 260);
        mix.Disabled = !Game.CanMix;
        mix.Pressed += () =>
        {
            Game.Mix(_hydration / 100f);
            Rebuild();
        };
        _content.AddChild(mix);
        if (!Game.CanMix)
            _content.AddChild(CozyUi.Label("Not enough ingredients for a batch. Order more from the Shop.", 16, CozyUi.Tomato));
        if (Game.Shelf.Count >= GameState.ShelfCapacity)
            _content.AddChild(CozyUi.Label("The proofing shelf is full: use some dough first.", 16, CozyUi.Tomato));
    }

    private void BuildKneading(DoughBall batch)
    {
        _kneadUi = true;
        _content.AddChild(CozyUi.Label("Knead the dough! Hold the left mouse button on it and work it around in big circles.", 17));

        var pad = new Panel { CustomMinimumSize = new Vector2(820, 260), MouseDefaultCursorShape = Control.CursorShape.Drag };
        pad.AddThemeStyleboxOverride("panel", CozyUi.Box(new Color(0.80f, 0.64f, 0.45f), new Color(0.6f, 0.44f, 0.3f), 3, 18, 0));
        var blob = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore, Size = new Vector2(190, 140) };
        var blobStyle = CozyUi.Box(new Color(0.86f, 0.76f, 0.60f), new Color(0.7f, 0.58f, 0.42f), 3, 70, 0);
        blob.AddThemeStyleboxOverride("panel", blobStyle);
        pad.AddChild(blob);
        _content.AddChild(pad);

        pad.GuiInput += e =>
        {
            if (e is InputEventMouseMotion m && m.ButtonMask.HasFlag(MouseButtonMask.Left))
            {
                batch.Knead = Mathf.Min(1f, batch.Knead + m.Relative.Length() / 7000f);
                _blobOffset = (_blobOffset + m.Relative * 0.35f).LimitLength(70f);
                Vector2 stretch = m.Relative.Abs() / 60f;
                _blobSquash = new Vector2(1f + Mathf.Min(stretch.X, 0.35f), 1f + Mathf.Min(stretch.Y, 0.35f));
            }
        };

        var bar = CozyUi.Bar(CozyUi.Crust, 360, 20);
        var state = CozyUi.Label("", 17);
        var row = CozyUi.Row(14);
        row.AddChild(bar);
        row.AddChild(state);
        _content.AddChild(row);

        var divide = CozyUi.Button($"Divide into {Recipe.BallsPerBatch} balls", CozyUi.Crust, 50, minWidth: 260);
        divide.Pressed += () =>
        {
            Game.DivideBatch();
            Rebuild();
        };
        _content.AddChild(divide);

        _live.Add(() =>
        {
            float dt = (float)GetProcessDeltaTime();
            _blobOffset = _blobOffset.Lerp(Vector2.Zero, 1f - Mathf.Exp(-4f * dt));
            _blobSquash = _blobSquash.Lerp(Vector2.One, 1f - Mathf.Exp(-6f * dt));
            Vector2 size = new Vector2(190, 140) * _blobSquash;
            blob.Size = size;
            blob.Position = pad.Size * 0.5f - size * 0.5f + _blobOffset;
            float k = batch.Knead;
            blobStyle.BgColor = new Color(0.86f, 0.76f, 0.60f).Lerp(new Color(0.97f, 0.91f, 0.80f), k);
            bar.Value = k;
            state.Text = k switch
            {
                < 0.25f => "Shaggy and sticky",
                < 0.6f => "Coming together",
                < 1f => "Getting smooth",
                _ => "Smooth and stretchy!",
            };
            divide.Disabled = k < 0.25f;
        });
    }

    // ------------------------------------------------------------------
    // Proofing
    // ------------------------------------------------------------------

    private void BuildProofing()
    {
        _panelTitle.Text = $"Proofing shelf  ({Game.Shelf.Count}/{GameState.ShelfCapacity})";
        _content.AddChild(CozyUi.Label("Dough balls rise here. Take one out when it says Ready! (about 2 hours).", 17));
        _content.AddChild(CozyUi.Label("Underproofed dough is springy and fights back. Overproofed dough is slack and tears.", 15, CozyUi.Soft));
        if (Game.Shelf.Count == 0)
        {
            _content.AddChild(CozyUi.Label("The shelf is empty. Make a batch at the Dough station.", 17, CozyUi.Tomato));
            return;
        }

        foreach (var ball in Game.Shelf)
        {
            var b = ball;
            var row = CozyUi.Row(14);
            var dot = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(44, 34) };
            dot.AddThemeStyleboxOverride("panel", CozyUi.Box(new Color(0.95f, 0.88f, 0.74f), new Color(0.7f, 0.58f, 0.42f), 2, 17, 0));
            var info = CozyUi.Label($"Batch {b.Batch}  ·  {b.Hydration * 100f:0}% water", 16);
            info.CustomMinimumSize = new Vector2(220, 0);
            var bar = CozyUi.Bar(CozyUi.Crust, 200, 18);
            var status = CozyUi.Label("", 17);
            status.CustomMinimumSize = new Vector2(140, 0);
            var use = CozyUi.Button("Use", CozyUi.Tomato, 38, minWidth: 130);
            use.Pressed += () => UseBall(b);
            row.AddChild(dot);
            row.AddChild(info);
            row.AddChild(bar);
            row.AddChild(status);
            row.AddChild(CozyUi.Spacer(expand: true));
            row.AddChild(use);
            _content.AddChild(row);

            _live.Add(() =>
            {
                bar.Value = Mathf.Clamp(b.Proof / 1.5f, 0f, 1f);
                status.Text = b.Status;
                status.AddThemeColorOverride("font_color", b.Status == "Ready!" ? CozyUi.Basil.Darkened(0.2f) : b.Proof >= 1.5f ? CozyUi.Tomato : CozyUi.Soft);
                float grow = 1f + Mathf.Min(b.Proof, 1.5f) * 0.25f; // the ball visibly puffs up
                dot.CustomMinimumSize = new Vector2(36, 28) * grow;
                use.Disabled = Pizza.HasDough;
                use.Text = Pizza.HasDough ? "Board busy" : "Use";
            });
        }
    }

    private void UseBall(DoughBall b)
    {
        if (Pizza.HasDough) return;
        Game.TakeBall(b);
        Pizza.LoadDough(b);
        if (b.Proof < 0.75f) Game.Say("This one hasn't risen much yet: expect it to be springy.");
        else if (b.Proof >= 1.5f) Game.Say("This one rose a bit too long: handle it gently, it tears easily.");
        else Game.Say("A perfectly proofed dough ball. Time to make a pizza!");
        ShowStation(Station.Pizza);
    }

    // ------------------------------------------------------------------
    // Counter
    // ------------------------------------------------------------------

    private void BuildCounter()
    {
        _panelTitle.Text = "Counter";
        if (!Game.Open)
            _content.AddChild(CozyUi.Label(Game.Minute >= GameState.ClosingTime
                ? "The shop is closed for today."
                : "The shop is closed. Press Open shop at the top when you have slices ready.", 17, CozyUi.Tomato));

        var cols = CozyUi.Row(24);
        _content.AddChild(cols);

        var left = CozyUi.Column(8);
        left.CustomMinimumSize = new Vector2(330, 0);
        cols.AddChild(left);
        left.AddChild(CozyUi.Label("Display case", 21));
        var groups = new SortedDictionary<string, List<Slice>>();
        foreach (var s in Game.Display)
        {
            if (!groups.TryGetValue(s.Kind, out var list)) groups[s.Kind] = list = new List<Slice>();
            list.Add(s);
        }
        if (groups.Count == 0)
            left.AddChild(CozyUi.Label("Empty. Bake a pizza and slice it!", 16, CozyUi.Soft));
        foreach (var (kind, list) in groups)
        {
            float q = 0f;
            foreach (var s in list) q += s.Quality;
            q /= list.Count;
            int stars = Mathf.Clamp(1 + Mathf.RoundToInt(q * 4f), 1, 5);
            left.AddChild(CozyUi.Label($"{kind}  x{list.Count}   ·   {stars}/5   ·   ${Game.Catalog.Price(kind):0.00}", 17));
        }
        left.AddChild(CozyUi.Spacer(0, 8));
        left.AddChild(CozyUi.Label("Menu", 18));
        foreach (var m in Game.Catalog.Menu)
            left.AddChild(CozyUi.Label($"{m.Name}   ${m.Price:0.00}", 15, CozyUi.Soft));

        var right = CozyUi.Column(10);
        right.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        cols.AddChild(right);
        right.AddChild(CozyUi.Label("Customers", 21));
        if (Customers.Queue.Count == 0)
            right.AddChild(CozyUi.Label(Game.Open ? "Nobody yet. They'll be along soon." : "No customers while the shop is closed.", 16, CozyUi.Soft));

        foreach (var customer in Customers.Queue)
        {
            var c = customer;
            var card = CozyUi.Card(CozyUi.Cream, 10);
            var row = CozyUi.Row(12);
            card.AddChild(row);
            var face = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(46, 46) };
            face.AddThemeStyleboxOverride("panel", CozyUi.Box(c.Color, c.Color.Darkened(0.3f), 3, 23, 0));
            row.AddChild(face);
            var text = CozyUi.Column(4);
            text.AddChild(CozyUi.Label(c.Name, 18));
            text.AddChild(CozyUi.Label($"Would like {CustomerManager.Describe(c)}", 15, CozyUi.Soft));
            var patience = CozyUi.Bar(CozyUi.Basil, 180, 10);
            text.AddChild(patience);
            row.AddChild(text);
            row.AddChild(CozyUi.Spacer(expand: true));
            var serve = CozyUi.Button("Serve", CozyUi.Basil, 42, minWidth: 130);
            serve.Pressed += () => Customers.Serve(c);
            row.AddChild(serve);
            right.AddChild(card);

            _live.Add(() =>
            {
                patience.Value = 1f - Mathf.Clamp((float)(Game.Now - c.ArrivedAt) / c.Patience, 0f, 1f);
                bool can = Customers.CanServe(c);
                serve.Disabled = !can;
                serve.Text = can ? "Serve" : "Don't have it";
            });
        }
    }

    // ------------------------------------------------------------------
    // Popups
    // ------------------------------------------------------------------

    private void ShowReport(PizzaReport report)
    {
        var col = OpenModal($"{report.Kind} pizza", $"{report.Stars}/5 stars");
        foreach (var p in report.Praise) col.AddChild(CozyUi.Label("+  " + p, 16, CozyUi.Basil.Darkened(0.25f)));
        int shown = 0;
        foreach (var t in report.Tips)
        {
            if (shown++ >= 3) break; // keep it encouraging: at most three tips
            col.AddChild(CozyUi.Label("•  " + t, 16, CozyUi.Soft));
        }
        col.AddChild(CozyUi.Spacer(0, 6));
        col.AddChild(CozyUi.Label($"{Recipe.SlicesPerPizza} slices went into the display case.", 17));
        AddModalButton(col, "Lovely!", CloseModal);
    }

    private void ShowDaySummary()
    {
        var t = Game.Today;
        var col = OpenModal($"Day {Game.Day} is done", "Time to put the chairs up.");
        void Line(string a, string b)
        {
            var r = CozyUi.Row();
            var l = CozyUi.Label(a, 17);
            l.CustomMinimumSize = new Vector2(260, 0);
            r.AddChild(l);
            r.AddChild(CozyUi.Label(b, 17));
            col.AddChild(r);
        }
        Line("Slice sales", $"${t.Sales:0.00}");
        Line("Tips", $"${t.Tips:0.00}");
        Line("Spent on ingredients", $"-${t.Spent:0.00}");
        Line("Profit", $"${t.Sales + t.Tips - t.Spent:0.00}");
        Line("Pizzas made", $"{t.PizzasMade}");
        Line("Slices sold", $"{t.SlicesSold}");
        Line("Happy customers", $"{t.CustomersServed}");
        if (t.CustomersLeft > 0) Line("Customers who gave up", $"{t.CustomersLeft}");
        if (Game.LeftoverSlices > 0) Line("Leftover slices", $"{Game.LeftoverSlices} (staff dinner!)");
        Line("Rating", $"{Game.Reputation:0.0}/5");
        col.AddChild(CozyUi.Label("Dough on the shelf rests in the fridge overnight.", 15, CozyUi.Soft));
        AddModalButton(col, $"Start day {Game.Day + 1}", () =>
        {
            CloseModal();
            Game.StartNextDay();
        });
    }

    private VBoxContainer OpenModal(string title, string subtitle)
    {
        CloseModal();
        _modalDim.Visible = true;
        Kitchen.Active = false;
        var card = CozyUi.Card(null, 26);
        card.CustomMinimumSize = new Vector2(520, 0);
        _modal.AddChild(card);
        var col = CozyUi.Column(8);
        card.AddChild(col);
        col.AddChild(CozyUi.Label(title, 28));
        col.AddChild(CozyUi.Label(subtitle, 19, CozyUi.Crust.Darkened(0.2f)));
        col.AddChild(CozyUi.Spacer(0, 6));
        return col;
    }

    private void AddModalButton(VBoxContainer col, string text, Action onPressed)
    {
        var row = CozyUi.Row(center: true);
        var b = CozyUi.Button(text, CozyUi.Basil, 48, minWidth: 200);
        b.Pressed += onPressed;
        row.AddChild(b);
        col.AddChild(CozyUi.Spacer(0, 6));
        col.AddChild(row);
    }

    private void CloseModal()
    {
        CozyUi.Clear(_modal);
        _modalDim.Visible = false;
        Kitchen.Active = _station == Station.Pizza;
    }

    private void ShowToast(string message)
    {
        var card = CozyUi.Card(new Color(1f, 0.96f, 0.88f, 0.96f), 10);
        var label = CozyUi.Label(message, 16);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.CustomMinimumSize = new Vector2(380, 0);
        card.AddChild(label);
        card.MouseFilter = Control.MouseFilterEnum.Ignore;
        _toasts.AddChild(card);
        while (_toasts.GetChildCount() > 5)
        {
            var old = _toasts.GetChild(0);
            _toasts.RemoveChild(old);
            old.QueueFree();
        }
        var tw = card.CreateTween();
        tw.TweenInterval(4.5);
        tw.TweenProperty(card, "modulate:a", 0f, 0.6f);
        tw.TweenCallback(Callable.From(card.QueueFree));
    }
}
