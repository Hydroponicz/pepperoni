using System.Collections.Generic;

namespace Pepperoni;

/// <summary>Something you can order from the supplier.</summary>
public sealed class ItemDef
{
    public string Id;
    public string Name;
    public string Unit;       // "g", "ml" or "pcs"
    public float PackSize;    // in Unit
    public float PackPrice;
    public string PackLabel;
}

public sealed class MenuItem
{
    public string Name;
    public float Price;       // per slice
}

/// <summary>Real-world-ish recipe numbers (a classic Neapolitan batch).</summary>
public static class Recipe
{
    public const float FlourG = 600f;
    public const float SaltG = 18f;
    public const float YeastG = 2f;
    public const int BallsPerBatch = 4;
    public const float CheeseGramsPerShred = 0.16f;
    public const int SlicesPerPizza = 8;
    public const float ProofReadyMinutes = 120f; // game minutes at room temperature
}

/// <summary>Ingredients you can buy and slices you can sell. Toppings come from the ToppingDefinitions.</summary>
public sealed class Catalog
{
    public const string Flour = "flour", Salt = "salt", Yeast = "yeast", Sauce = "sauce", Cheese = "mozzarella";
    public const string Any = "Any slice", CheeseSlice = "Cheese", Margherita = "Margherita", Veggie = "Veggie", Supreme = "Supreme";

    public readonly List<ItemDef> Items = new();
    public readonly Dictionary<string, ItemDef> ById = new();
    public readonly List<MenuItem> Menu = new();
    public readonly ToppingDefinition[] Toppings;

    public Catalog(ToppingDefinition[] toppings)
    {
        Toppings = toppings;
        Add(Flour, "Flour", "g", 5000f, 6f, "5 kg sack");
        Add(Salt, "Sea salt", "g", 1000f, 1f, "1 kg box");
        Add(Yeast, "Yeast", "g", 100f, 3f, "100 g jar");
        Add(Sauce, "Tomato sauce", "ml", 1000f, 3f, "1 L can");
        Add(Cheese, "Mozzarella", "g", 1000f, 8f, "1 kg bag");
        foreach (var t in toppings)
            Add(t.DisplayName, t.DisplayName, "pcs", t.PackSize, t.PackPrice, $"pack of {t.PackSize:0}");

        Menu.Add(new MenuItem { Name = CheeseSlice, Price = 3.0f });
        bool hasBasil = false;
        foreach (var t in toppings)
        {
            if (t.DisplayName == "Basil") { hasBasil = true; continue; }
            Menu.Add(new MenuItem { Name = t.DisplayName, Price = 3.5f + t.SliceBonus });
        }
        if (hasBasil) Menu.Add(new MenuItem { Name = Margherita, Price = 3.5f });
        Menu.Add(new MenuItem { Name = Veggie, Price = 4.0f });
        Menu.Add(new MenuItem { Name = Supreme, Price = 4.5f });
    }

    private void Add(string id, string name, string unit, float pack, float price, string label)
    {
        var item = new ItemDef { Id = id, Name = name, Unit = unit, PackSize = pack, PackPrice = price, PackLabel = label };
        Items.Add(item);
        ById[id] = item;
    }

    public float Price(string kind)
    {
        foreach (var m in Menu) if (m.Name == kind) return m.Price;
        return 3f;
    }

    public string Amount(string id, float amount)
    {
        string unit = ById.TryGetValue(id, out var item) ? item.Unit : "";
        return unit switch
        {
            "g" => amount >= 1000f ? $"{amount / 1000f:0.0} kg" : $"{amount:0} g",
            "ml" => amount >= 1000f ? $"{amount / 1000f:0.0} L" : $"{amount:0} ml",
            _ => $"{amount:0}",
        };
    }
}
