# Pepperoni 🍕

A cozy, low-poly pizza-making game. Godot **4.7.2 .NET (C#)**, Jolt physics.

Open the folder in the Godot 4.7.2 **.NET** editor, press **Build** (hammer icon),
then run. The kitchen is built in code (`scripts/Main.cs`), so `scenes/Main.tscn`
is just a root node.

## How to play

You run a little slice shop. The tabs at the top are your stations:

1. **Shop**: order ingredients. Deliveries arrive 30 game minutes later.
2. **Dough**: pick how much water (58–75%), mix, then **knead** by dragging the
   dough around in circles, and divide it into 4 balls.
3. **Proofing**: balls rise for about 2 game hours. Take one out when it says
   *Ready!* Underproofed dough is springy; overproofed dough is slack and tears.
4. **Pizza**: shape, sauce, cheese, toppings and bake (as before). Everything you use
   comes out of your pantry. Then **Slice & sell** grades the pizza and puts 8 slices
   in the display case. The pizza's toppings decide the slice type (Pepperoni, Veggie,
   Supreme, Margherita...).
5. **Counter**: press **Open shop**. Customers come in (busier at lunch and dinner, and
   as your rating grows), ask for slices and pay the menu price plus a tip for quality
   and freshness.

The shop closes at 20:00 and the day ends at 21:00 with a summary. Dough on the shelf
keeps overnight. One real second is one game minute; the Speed button goes up to 4x.

### Pizza board controls

| Tool | Left mouse | Right mouse |
|---|---|---|
| Shape | hold on the ball to press it flat | drag across the dough = rolling pin |
| Sauce | hold still to pour, move in a spiral to spread | pour |
| Cheese | hold to sprinkle | |
| Toppings (pick one in the row above) | drop; hold to keep dropping, flick to toss | remove a topping |
| Bake | into the oven | |

Keys 1–5 switch tools · B bakes · wheel = zoom · middle-drag = orbit · Q/E = previous/next topping.
The dough locks once sauce or toppings go on it.

## Code map

| Area | Files |
|---|---|
| Game state, pantry, clock, days | `scripts/Game/GameState.cs`, `scripts/Game/Catalog.cs` |
| Customers | `scripts/Game/CustomerManager.cs` |
| Pizza grading and slice type | `scripts/Game/PizzaGrader.cs` |
| Screens and popups | `scripts/UI/GameUi.cs`, `scripts/UI/CozyUi.cs` |
| Pizza board tools | `scripts/KitchenController.cs` |

## How the physics works (and why it feels good)

| System | File | Model |
|---|---|---|
| Dough | `scripts/Pizza/DoughSim.cs` | Starts as a dough ball. A thickness **height field** on the pizza grid; dough is a stiff paste that keeps its shape until something presses it. Tools are solid surfaces: the **palm** sinks in and the dough under it flows out sideways (a smooth pressure-driven flow) and piles into a **cornicione** around the hand. The **rolling pin** presses its strip about a third thinner per pass (with a little gluten springback), and the squeezed-out dough makes the sheet longer at both ends, so it grows in the rolling direction like real dough. Small ripples even out and surface tension keeps the outline smooth. Volume is exactly conserved; marching-squares mesh. |
| Sauce | `scripts/Pizza/SauceLayer.cs` | Fluid height field (mm per cell). The ladle drags sauce along and pushes the excess outward, which gives the satisfying spiral spread. The crust edge holds it in. Shown through a float texture in `dough.gdshader`. |
| Cheese | `scripts/Pizza/CheeseLayer.cs` | Thousands of cheap MultiMesh shreds with air drag that land on the real surface height and **pile up**. They melt, spread and brown in the oven. |
| Toppings | `scripts/Pizza/Topping*.cs` | Jolt rigid bodies with "feel" layers: sauce stickiness, roll-to-flat torque, squash on impact, freeze when settled. In the oven they shrink, brown, ride up with the rising crust, and pepperoni **cups**. |
| Bake | `scripts/Pizza/Pizza.cs` | One 0→1 value drives oven spring (rim puffs), browning, leopard spots, cheese melt, pepperoni cupping and an oven glow. |

Everything uses real-world units (meters, kg). The tuning knobs are `[Export]`ed
on each node; the most useful ones are `HandPressSpeed`, `HandGap`, `PinBite`, `PinGap` (KitchenController),
`Springback`, `RimSlope`, `LateralSpread`, `Leveling`, `EdgeTension` (DoughSim) and `PressureSpread` (SauceLayer).

## Art

See **[docs/ART_STYLE_MESHY.md](docs/ART_STYLE_MESHY.md)** for the Meshy.ai prompt
system. All meshes are re-shaded with the shared toon lighting in
`shaders/cozy_light.gdshaderinc`, so generated assets match each other.
