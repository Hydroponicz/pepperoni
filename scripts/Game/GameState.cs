using Godot;
using System;
using System.Collections.Generic;

namespace Pepperoni;

public sealed class DoughBall
{
    public int Batch;
    public float Hydration;   // 0.58 .. 0.75 (water / flour)
    public float Knead;       // 0 .. 1
    public float ProofMinutes;

    public float Proof => ProofMinutes / Recipe.ProofReadyMinutes; // 1 = perfectly ready

    public string Status => Proof switch
    {
        < 0.75f => "Rising",
        < 1.5f => "Ready!",
        < 2.5f => "Over-proofing",
        _ => "Over-proofed",
    };

    /// <summary>How good this ball will be to work with, 0..1.</summary>
    public float ProofQuality => Proof switch
    {
        < 0.75f => 0.3f + 0.5f * (Proof / 0.75f),
        < 1.5f => 1f,
        < 2.5f => 1f - (Proof - 1.5f) * 0.55f,
        _ => 0.4f,
    };
}

public sealed class Slice
{
    public string Kind;
    public float Quality;  // 0..1
    public double MadeAt;  // absolute game minutes
}

public sealed class Delivery
{
    public string ItemId;
    public double ArrivesAt;
}

public sealed class DayStats
{
    public float Sales, Tips, Spent;
    public int SlicesSold, CustomersServed, CustomersLeft, PizzasMade;
}

/// <summary>
/// The shop's whole state: money, clock, pantry, dough on the proofing shelf,
/// slices in the display case and deliveries on the way. Plain data plus a
/// clock; the UI listens to <see cref="Changed"/> and <see cref="Toast"/>.
/// One real second = one game minute (adjust MinutesPerSecond / Speed).
/// </summary>
public partial class GameState : Node
{
    [Signal] public delegate void ChangedEventHandler();
    [Signal] public delegate void ToastEventHandler(string message);
    [Signal] public delegate void DayEndedEventHandler();

    public const float DayStart = 8 * 60, ClosingTime = 20 * 60, DayEnd = 21 * 60;
    public const int DeliveryMinutes = 30;
    public const int ShelfCapacity = 12;

    [Export] public float MinutesPerSecond = 1f;
    [Export] public float StartingMoney = 40f;

    public Catalog Catalog { get; private set; }
    public float Money { get; private set; }
    public int Day { get; private set; } = 1;
    public float Minute { get; private set; } = DayStart; // minutes since midnight
    public bool Open { get; private set; }
    public bool WasOpenToday { get; private set; }
    public float Speed { get; set; } = 1f;
    public bool Paused { get; private set; }
    public float Reputation { get; private set; } = 3f;   // 0..5
    public DayStats Today { get; private set; } = new();

    public readonly Dictionary<string, float> Inventory = new();
    public readonly List<DoughBall> Shelf = new();
    public readonly List<Slice> Display = new();
    public readonly List<Delivery> Deliveries = new();

    /// <summary>A batch that has been mixed but not yet divided into balls.</summary>
    public DoughBall MixingBatch { get; set; }

    private int _batchCounter;

    public double Now => (Day - 1) * 1440.0 + Minute;

    public void Init(Catalog catalog)
    {
        Catalog = catalog;
        Money = StartingMoney;
        foreach (var item in catalog.Items) Inventory[item.Id] = 0f;
        // A starter pantry and two ready dough balls, so the first pizza can happen right away.
        Inventory[Catalog.Flour] = 2400f;
        Inventory[Catalog.Salt] = 200f;
        Inventory[Catalog.Yeast] = 20f;
        Inventory[Catalog.Sauce] = 500f;
        Inventory[Catalog.Cheese] = 600f;
        foreach (var t in catalog.Toppings) Inventory[t.DisplayName] = t.DisplayName is "Pepperoni" ? 40f : 12f;
        _batchCounter = 1;
        for (int i = 0; i < 2; i++)
            Shelf.Add(new DoughBall { Batch = 1, Hydration = 0.65f, Knead = 1f, ProofMinutes = Recipe.ProofReadyMinutes });
    }

    public override void _Process(double delta)
    {
        if (Paused) return;
        float dm = (float)delta * MinutesPerSecond * Speed;
        Minute += dm;
        foreach (var b in Shelf) b.ProofMinutes += dm * Mathf.Lerp(0.85f, 1.2f, (b.Hydration - 0.58f) / 0.17f); // wetter dough rises faster

        for (int i = Deliveries.Count - 1; i >= 0; i--)
        {
            if (Now < Deliveries[i].ArrivesAt) continue;
            var item = Catalog.ById[Deliveries[i].ItemId];
            Inventory[item.Id] += item.PackSize;
            Deliveries.RemoveAt(i);
            Say($"Delivery arrived: {item.Name} ({item.PackLabel})");
            EmitSignal(SignalName.Changed);
        }

        if (Open && Minute >= ClosingTime)
        {
            Open = false;
            Say("Closing time! No new customers today.");
            EmitSignal(SignalName.Changed);
        }
        if (Minute >= DayEnd) EndDay();
    }

    // ------------------------------------------------------------------
    // Shop
    // ------------------------------------------------------------------

    public void SetOpen(bool open)
    {
        if (open && Minute >= ClosingTime) return;
        Open = open;
        if (open) WasOpenToday = true;
        Say(open ? "The shop is open. Customers will start coming in." : "The shop is closed.");
        EmitSignal(SignalName.Changed);
    }

    public bool Buy(string itemId)
    {
        var item = Catalog.ById[itemId];
        if (Money < item.PackPrice) { Say("Not enough money for that."); return false; }
        Money -= item.PackPrice;
        Today.Spent += item.PackPrice;
        Deliveries.Add(new Delivery { ItemId = itemId, ArrivesAt = Now + DeliveryMinutes });
        Say($"Ordered {item.Name}. It arrives in {DeliveryMinutes} minutes.");
        EmitSignal(SignalName.Changed);
        return true;
    }

    public float Have(string id) => Inventory.TryGetValue(id, out float v) ? v : 0f;

    /// <summary>Uses up to <paramref name="amount"/>; returns how much was actually used.</summary>
    public float Use(string id, float amount)
    {
        float used = Mathf.Min(Have(id), amount);
        Inventory[id] = Have(id) - used;
        return used;
    }

    public void Earn(float sales, float tips)
    {
        Money += sales + tips;
        Today.Sales += sales;
        Today.Tips += tips;
        EmitSignal(SignalName.Changed);
    }

    public void AdjustReputation(float towards, float weight)
    {
        Reputation = Mathf.Clamp(Mathf.Lerp(Reputation, towards, weight), 0f, 5f);
    }

    // ------------------------------------------------------------------
    // Dough
    // ------------------------------------------------------------------

    public bool CanMix => MixingBatch == null && Have(Catalog.Flour) >= Recipe.FlourG
        && Have(Catalog.Salt) >= Recipe.SaltG && Have(Catalog.Yeast) >= Recipe.YeastG;

    public void Mix(float hydration)
    {
        if (!CanMix) return;
        Use(Catalog.Flour, Recipe.FlourG);
        Use(Catalog.Salt, Recipe.SaltG);
        Use(Catalog.Yeast, Recipe.YeastG);
        MixingBatch = new DoughBall { Batch = ++_batchCounter, Hydration = hydration, Knead = 0f };
        EmitSignal(SignalName.Changed);
    }

    public void DivideBatch()
    {
        if (MixingBatch == null) return;
        int room = ShelfCapacity - Shelf.Count;
        int balls = Math.Min(Recipe.BallsPerBatch, room);
        for (int i = 0; i < balls; i++)
            Shelf.Add(new DoughBall { Batch = MixingBatch.Batch, Hydration = MixingBatch.Hydration, Knead = MixingBatch.Knead });
        Say(balls < Recipe.BallsPerBatch
            ? $"The shelf is full: {balls} balls went up to proof, the rest became a snack."
            : $"{balls} dough balls are on the proofing shelf.");
        MixingBatch = null;
        EmitSignal(SignalName.Changed);
    }

    public void TakeBall(DoughBall ball)
    {
        Shelf.Remove(ball);
        EmitSignal(SignalName.Changed);
    }

    // ------------------------------------------------------------------
    // Display case
    // ------------------------------------------------------------------

    public void AddSlices(string kind, float quality, int count)
    {
        for (int i = 0; i < count; i++) Display.Add(new Slice { Kind = kind, Quality = quality, MadeAt = Now });
        Today.PizzasMade++;
        EmitSignal(SignalName.Changed);
    }

    /// <summary>Slices lose a little value after an hour in the case, more after three.</summary>
    public float Freshness(Slice s)
    {
        double age = Now - s.MadeAt;
        return Mathf.Clamp(1f - (float)(age - 60.0) / 240f, 0.5f, 1f);
    }

    public int CountSlices(string kind)
    {
        int n = 0;
        foreach (var s in Display) if (kind == Catalog.Any || s.Kind == kind) n++;
        return n;
    }

    // ------------------------------------------------------------------
    // Days
    // ------------------------------------------------------------------

    public void EndDay()
    {
        if (Paused) return;
        Paused = true;
        Open = false;
        EmitSignal(SignalName.DayEnded);
        EmitSignal(SignalName.Changed);
    }

    public int LeftoverSlices => Display.Count;

    public void StartNextDay()
    {
        Day++;
        Minute = DayStart;
        Display.Clear();               // leftovers become the staff dinner
        Today = new DayStats();
        WasOpenToday = false;
        Paused = false;                // dough rested in the fridge overnight: its proof didn't advance
        Say($"Good morning! Day {Day}.");
        EmitSignal(SignalName.Changed);
    }

    public string ClockText
    {
        get
        {
            int m = (int)Minute;
            return $"{m / 60:00}:{m % 60:00}";
        }
    }

    public void Say(string message) => EmitSignal(SignalName.Toast, message);
}
