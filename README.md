# Pepperoni 🍕

A cozy, low-poly pizza-making game. Godot **4.7.2 .NET (C#)**, Jolt physics.

Open the folder in the Godot 4.7.2 **.NET** editor, press **Build** (hammer icon),
then run. The kitchen is built in code (`scripts/Main.cs`), so `scenes/Main.tscn`
is just a root node.

## Controls

| Key | Tool | Left mouse | Right mouse |
|---|---|---|---|
| 1 | Shape | press & stretch with your hands | drag = rolling pin |
| 2 | Sauce | spread with the ladle (spiral outward) | pour more |
| 3 | Cheese | sprinkle | |
| 4 | Toppings (Q/E to choose) | drop; flick the mouse to toss | remove |
| 5 / B | Bake | into the oven | |

R = new pizza · wheel = zoom · middle-drag = orbit

## How the physics works (and why it feels good)

| System | File | Model |
|---|---|---|
| Dough | `scripts/Pizza/DoughSim.cs` | 2D triangle mesh; each triangle holds a fixed **volume**, so thickness = volume ÷ area. Hands spread the dough evenly and it piles up at the edge into a **real cornicione**. The rolling pin thins it to the pin gap. Gluten springs back and slowly relaxes; thick dough slumps. Position-based solver, so it can't explode. |
| Sauce | `scripts/Pizza/SauceLayer.cs` | Fluid height field (mm per cell). The ladle drags sauce along and pushes the excess outward, which gives the satisfying spiral spread. The crust edge holds it in. Shown through a float texture in `dough.gdshader`. |
| Cheese | `scripts/Pizza/CheeseLayer.cs` | Thousands of cheap MultiMesh shreds with air drag that land on the real surface height and **pile up**. They melt, spread and brown in the oven. |
| Toppings | `scripts/Pizza/Topping*.cs` | Jolt rigid bodies with "feel" layers: sauce stickiness, roll-to-flat torque, squash on impact, freeze when settled. In the oven they shrink, brown, ride up with the rising crust, and pepperoni **cups**. |
| Bake | `scripts/Pizza/Pizza.cs` | One 0→1 value drives oven spring (rim puffs), browning, leopard spots, cheese melt, pepperoni cupping and an oven glow. |

Everything uses real-world units (meters, kg). The tuning knobs are `[Export]`ed
on each node; the most useful ones are `HandRate`, `PinRate`, `ElasticReturn`,
`GlutenRelax` and `PressureSpread`.

## Art

See **[docs/ART_STYLE_MESHY.md](docs/ART_STYLE_MESHY.md)** for the Meshy.ai prompt
system. All meshes are re-shaded with the shared toon lighting in
`shaders/cozy_light.gdshaderinc`, so generated assets match each other.
