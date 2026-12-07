using Godot;
using System.Collections.Generic;

namespace Pepperoni;

public sealed class Customer
{
    public string Name;
    public Color Color;
    public string Kind;      // a menu item or Catalog.Any
    public int Quantity;
    public double ArrivedAt;
    public float Patience;   // game minutes
}

/// <summary>
/// Customers drift in while the shop is open: more at lunch and dinner, and
/// more as your reputation grows. They ask for slices (usually something you
/// have, sometimes something you don't), wait patiently, pay the menu price
/// and tip for quality. A customer who gives up costs a little reputation.
/// </summary>
public partial class CustomerManager : Node
{
    [Export] public float BaseCustomersPerHour = 3f;
    [Export] public int MaxQueue = 5;

    public GameState Game { get; set; }
    public readonly List<Customer> Queue = new();

    private readonly RandomNumberGenerator _rng = new();
    private static readonly string[] Names =
    {
        "Rosa", "Mateo", "Hana", "Otis", "Priya", "Benny", "Luna", "Theo", "Ines", "Kofi",
        "Mabel", "Sven", "Aiko", "Jun", "Wren", "Nico", "Ada", "Felix", "Noor", "Pip",
    };
    private static readonly Color[] Colors =
    {
        new(0.85f, 0.55f, 0.45f), new(0.55f, 0.70f, 0.55f), new(0.60f, 0.62f, 0.82f),
        new(0.90f, 0.75f, 0.45f), new(0.75f, 0.55f, 0.75f), new(0.50f, 0.72f, 0.78f),
    };

    public override void _Ready()
    {
        _rng.Randomize();
        Game.DayEnded += () => Queue.Clear(); // everyone heads home at the end of the day
    }

    public override void _Process(double delta)
    {
        if (Game == null || Game.Paused) return;
        float dm = (float)delta * Game.MinutesPerSecond * Game.Speed;

        if (Game.Open && Queue.Count < MaxQueue && _rng.Randf() < ArrivalRate() / 60f * dm)
            Arrive();

        for (int i = Queue.Count - 1; i >= 0; i--)
        {
            var c = Queue[i];
            bool closingUp = Game.Minute >= GameState.DayEnd - 5f;
            if (Game.Now - c.ArrivedAt < c.Patience && !closingUp) continue;
            Queue.RemoveAt(i);
            Game.Today.CustomersLeft++;
            Game.AdjustReputation(Game.Reputation - 0.6f, 0.25f);
            Game.Say($"{c.Name} got tired of waiting and left.");
            Game.EmitSignal(GameState.SignalName.Changed);
        }
    }

    // Customers per game hour: lunch and dinner rushes, scaled by reputation.
    private float ArrivalRate()
    {
        float h = Game.Minute / 60f;
        float rush = 1f + 1.2f * Bell(h, 12.5f, 1.2f) + 1.5f * Bell(h, 18.5f, 1.3f);
        return BaseCustomersPerHour * rush * (0.5f + Game.Reputation / 5f);
    }

    private static float Bell(float x, float mu, float sigma) => Mathf.Exp(-(x - mu) * (x - mu) / (2f * sigma * sigma));

    private void Arrive()
    {
        // Mostly ask for things that are in the case: a cozy game shouldn't feel unfair.
        string kind;
        float roll = _rng.Randf();
        var available = new List<string>();
        foreach (var s in Game.Display) if (!available.Contains(s.Kind)) available.Add(s.Kind);
        if (roll < 0.3f) kind = Catalog.Any;
        else if (roll < 0.8f && available.Count > 0) kind = available[_rng.RandiRange(0, available.Count - 1)];
        else kind = Game.Catalog.Menu[_rng.RandiRange(0, Game.Catalog.Menu.Count - 1)].Name;

        var c = new Customer
        {
            Name = Names[_rng.RandiRange(0, Names.Length - 1)],
            Color = Colors[_rng.RandiRange(0, Colors.Length - 1)],
            Kind = kind,
            Quantity = _rng.Randf() < 0.6f ? 1 : _rng.Randf() < 0.75f ? 2 : 3,
            ArrivedAt = Game.Now,
            Patience = _rng.RandfRange(70f, 130f),
        };
        Queue.Add(c);
        Game.Say($"{c.Name} came in for {Describe(c)}.");
        Game.EmitSignal(GameState.SignalName.Changed);
    }

    public static string Describe(Customer c) =>
        c.Kind == Catalog.Any
            ? (c.Quantity == 1 ? "any slice" : $"{c.Quantity} slices of anything")
            : $"{c.Quantity} {c.Kind} slice{(c.Quantity > 1 ? "s" : "")}";

    public bool CanServe(Customer c) => Game.CountSlices(c.Kind) >= c.Quantity;

    public void Serve(Customer c)
    {
        if (!CanServe(c)) return;
        // Hand over the best (and freshest) matching slices first.
        var picks = new List<Slice>();
        foreach (var s in Game.Display) if (c.Kind == Catalog.Any || s.Kind == c.Kind) picks.Add(s);
        picks.Sort((a, b) => (b.Quality * Game.Freshness(b)).CompareTo(a.Quality * Game.Freshness(a)));

        float sales = 0f, quality = 0f;
        for (int i = 0; i < c.Quantity; i++)
        {
            var s = picks[i];
            float fresh = Game.Freshness(s);
            sales += Game.Catalog.Price(s.Kind) * fresh;
            quality += s.Quality * fresh;
            Game.Display.Remove(s);
        }
        quality /= c.Quantity;
        float waited = (float)(Game.Now - c.ArrivedAt) / c.Patience;
        float tips = sales * 0.35f * Mathf.Clamp((quality - 0.45f) * 2f, 0f, 1f) * (1f - 0.5f * waited);

        Queue.Remove(c);
        Game.Today.CustomersServed++;
        Game.Today.SlicesSold += c.Quantity;
        Game.AdjustReputation(quality * 5f, 0.12f);
        Game.Earn(sales, tips);
        Game.Say($"{c.Name}: \"{Quote(quality)}\"  +${sales + tips:0.00}");
    }

    private string Quote(float q)
    {
        string[] lines = q switch
        {
            > 0.85f => new[] { "This is the best slice in town!", "Wow. I'm telling all my friends.", "Perfect crust. Perfect everything." },
            > 0.65f => new[] { "Mmm, so good!", "Smells amazing in here.", "Just what I needed today." },
            > 0.45f => new[] { "Pretty tasty, thanks!", "Nice and warm.", "Thanks, see you soon." },
            _ => new[] { "Hmm, it's... food. Thanks.", "Bit of an odd one, but thanks.", "I'll eat it on the way." },
        };
        return lines[_rng.RandiRange(0, lines.Length - 1)];
    }
}
