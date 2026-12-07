# Pepperoni art style guide for Meshy.ai

**Style name: "Warm Crumb".** Low-poly, cozy, toy-like kitchen diorama.
Everything should look like it was carved from soft wood and painted with a
small set of warm colours: chunky, readable shapes, gentle bevels, flat colour
blocks and no fussy detail.

AI generators drift. Consistency comes from three things together:

1. **The same prompt skeleton every time** (prefix + subject + suffix below).
2. **One anchor asset** used as an image or style reference for everything after it.
3. **Normalising in Godot**: every topping and prop is re-shaded with
   `shaders/cozy_prop.gdshader` (shared toon lighting, a `saturation` knob and a
   tint), and toppings are auto-scaled to real-world size by `ToppingFactory`.
   A Meshy texture that comes out a bit off still sits in the same world.

---

## 1. The prompt skeleton

Build every prompt as **PREFIX + SUBJECT + SUFFIX**. Only edit the SUBJECT.

### PREFIX (copy verbatim)

```
Low poly stylized 3D game asset, cozy handcrafted toy-like look, chunky simplified
shapes with soft rounded bevels, visible flat-shaded facets, warm muted pastel colors,
simple hand-painted color blocks, minimal surface detail, matte finish,
```

### SUBJECT (one object, described by shape and colour)

Describe **one** object, its **silhouette**, its **2–4 main colours** and its
**proportions**. Leave out brand names, story and adjectives like "delicious".

```
a single round pepperoni slice, flat disc, deep tomato red with a few small cream fat
speckles, slightly darker rim,
```

### SUFFIX (copy verbatim)

```
single isolated object, centered, lying flat on the ground plane, no base, no pedestal,
no background, no text, no logo, even neutral lighting, no baked shadows or highlights
in the texture
```

### Texture / refine prompt (when Meshy asks for one separately)

```
flat hand-painted albedo, large soft color areas, subtle painterly gradients, warm cozy
palette, no baked lighting, no ambient occlusion, no specular highlights, no photo detail
```

### Negative prompt (if your Meshy mode has the field)

```
photorealistic, realistic scan, PBR, noisy texture, high frequency detail, glossy, metallic,
chrome, text, watermark, logo, base plate, pedestal, multiple objects, pile, stack,
thin spikes, floating parts, harsh shadows
```

---

## 2. Meshy settings (keep these the same for every asset)

| Setting | Value | Why |
|---|---|---|
| Workflow | Text-to-3D for the anchor, then **Image-to-3D / texture style reference** using the anchor's render | Locks the look to one approved asset |
| Art style (if offered) | The stylised / non-realistic option | Realistic modes add photo noise |
| Topology | **Triangle** | Low-poly faceting reads better |
| Target polycount | Use the table below; **Remesh** down if needed | Keeps the faceted look uniform across assets |
| Symmetry | On for tools/props, Off/Auto for organic toppings (basil, onion) | |
| Seed | Re-use the anchor's seed when the UI lets you | Less drift |
| Export | **GLB**, Y-up | Godot imports it directly |

### Polycount budget (triangles)

| Class | Examples | Target |
|---|---|---|
| Toppings | pepperoni, olive, basil, mushroom | **150–600** |
| Hand tools | rolling pin, ladle, cheese bowl, pizza cutter | **400–1,500** |
| Props | flour sack, jars, plants, cans | **800–3,000** |
| Hero pieces | brick oven, counter, shelf | **2,000–6,000** |

For pepperoni, keep at least ~16 vertices around the edge. The oven "cupping"
effect bends the rim up, so it needs edge vertices to bend.

---

## 3. Palette ("Warm Crumb")

Meshy won't follow hex codes exactly, so put the **colour words** in prompts. Use
the hex values for tints in Godot (`ToppingDefinition.Tint`, `albedo_color`).

| Role | Word to use in prompts | Hex |
|---|---|---|
| Dough / cream | warm cream, soft ivory | `#F7E8CA` |
| Crust baked | golden honey brown | `#EDAB5E` |
| Char | dark cocoa brown | `#523020` |
| Sauce | tomato red | `#D12E1A` |
| Pepperoni | deep brick red | `#BD2B21` |
| Basil / peppers | soft basil green | `#468F3D` |
| Olive | plum black | `#2B2129` |
| Cheese | buttery cream yellow | `#FFE69E` |
| Wood (tools, counter) | warm maple / light oak | `#C79469` / `#EDCC9E` |
| Accent (tiles, cloth) | dusty sage, muted terracotta, soft butter yellow | `#A9BFA0` `#C97B5A` `#F2D98B` |
| Shadow / ambient | soft lilac (set in Godot, never in textures) | `#D1C2DB` |

**Value rule:** the pizza and its toppings carry the most saturation and contrast.
Background props are **lighter and less saturated**, so the eye stays on the pizza.
If a prop comes out too loud, lower `saturation` on its material to about 0.7 instead
of regenerating it.

---

## 4. Shape language

- **Chunky and readable from the game camera**, which looks down at about 50°.
  Check the silhouette from that angle and from directly above.
- **Soft bevels, no sharp knife edges.** Corners look like worn wood or soft clay.
- **Slightly oversized handles and knobs** (toy proportions, about 1.2×).
- **No thin parts under ~3 mm in real scale**: they flicker and alias at game distance.
- **Gentle imperfection**: slices slightly irregular, not perfect circles. Ask for
  "slightly irregular hand-cut edge".
- **One object per generation.** Meshy loves piles; always say "a single …".

---

## 5. Ready-to-use SUBJECT lines

Paste these between the PREFIX and SUFFIX.

### Toppings (generate lying flat, one piece)
| Asset | SUBJECT |
|---|---|
| Pepperoni | `a single round pepperoni slice, flat thin disc, deep brick red with a few small cream fat speckles, slightly irregular hand-cut edge,` |
| Mushroom | `a single thin button mushroom slice seen from the side profile shape, flat, pale beige cap edge and cream stem, light brown gills line,` |
| Black olive | `a single sliced black olive ring, short thick donut shape with a round hole, plum black, soft satin look,` |
| Basil | `a single fresh basil leaf, flat with a gentle curl, soft basil green with a lighter center vein, rounded leaf shape,` |
| Green pepper | `a single green bell pepper strip, short curved flat crescent, soft basil green outside and pale green inside,` |
| Red onion | `a single thin red onion ring, flat circle band, muted purple-pink outer edge and pale cream inner,` |
| Cherry tomato | `a single cherry tomato half, flat cut side down, tomato red with simple pale seed pattern on top,` |
| Pineapple | `a single small pineapple chunk, chunky wedge, soft butter yellow,` |
| Ham | `a single small square piece of ham, flat, soft pink with slightly lighter edge,` |
| Jalapeño | `a single jalapeño slice, flat round ring, green outer ring with pale seeds center,` |
| Torn mozzarella | `a single torn piece of fresh mozzarella, soft flattened blob, milky ivory,` |

### Tools
| Asset | SUBJECT |
|---|---|
| Rolling pin | `a classic wooden rolling pin with two round handles, light oak, smooth chunky cylinder,` |
| Sauce ladle | `a flat-bottomed pizza sauce ladle, round shallow metal-looking cup painted soft grey, warm maple wooden handle,` |
| Cheese bowl | `a small round ceramic bowl, soft butter yellow glaze, filled with a mound of shredded white cheese,` |
| Pizza peel | `a wooden pizza peel paddle with a long handle, light oak, rounded paddle head,` |
| Pizza cutter | `a pizza cutter wheel with a chunky wooden handle, soft grey wheel, warm maple handle,` |

### Kitchen props
| Asset | SUBJECT |
|---|---|
| Brick oven | `a small dome-shaped wood-fired pizza oven, rounded muted terracotta bricks, cream mortar, arched dark opening, small chimney,` |
| Counter | `a chunky wooden kitchen countertop block, light oak top, dusty sage painted cabinet front with round knobs,` |
| Flour sack | `a small cloth flour sack tied with string, cream canvas, slightly slumped, a light dusting of flour,` |
| Tomato can | `a short round tin can, plain muted terracotta label with a simple cream stripe, no text,` |
| Olive oil bottle | `a short rounded glass oil bottle painted soft olive green with a cork stopper,` |
| Potted basil | `a small terracotta pot with a bushy basil plant, chunky rounded leaves, soft basil green,` |
| Herb jars | `three small round spice jars with cork lids, cream, sage and terracotta colored,` |
| Wall shelf | `a simple wooden wall shelf with two chunky brackets, light oak,` |
| Hanging pans | `a small copper-colored saucepan painted muted terracotta orange, chunky handle,` |
| Window | `a small kitchen window with a rounded top, cream frame, soft sky blue glass panes, a tiny plant on the sill,` |

---

## 6. Workflow checklist

1. **Make the anchor first.** Generate the rolling pin until it looks right. This
   asset *is* the style. Render or screenshot it on a neutral background.
2. **Generate everything else with that anchor as reference** (image / style
   reference), using the same PREFIX and SUFFIX.
3. **Remesh** to the polycount target and use triangle topology.
4. **Export GLB** to `assets/meshy/<toppings|tools|props>/<name>.glb`.
5. **In Godot**
   - **Toppings:** create a `ToppingDefinition` resource (right-click › New Resource ›
     ToppingDefinition), set `VisualScene` to the .glb and keep `AutoFit` on. Its
     `Size` is the real size it gets scaled to. Add it to the `Toppings` array on
     the Main node.
   - **Props:** give the mesh a ShaderMaterial using `cozy_prop.gdshader` and plug
     Meshy's albedo texture into `albedo_tex`.
6. **Side-by-side check:** drop the new asset next to the anchor in the scene. If it
   looks off, fix it in this order: (a) `saturation`/tint on the material, (b)
   re-texture with the texture prompt, (c) regenerate.

### Real-world sizes (what AutoFit scales to)

| Topping | Size (m) X × Y(thickness) × Z |
|---|---|
| Pepperoni | 0.042 × 0.0035 × 0.042 |
| Mushroom slice | 0.032 × 0.004 × 0.026 |
| Olive ring | 0.018 × 0.008 × 0.018 |
| Basil leaf | 0.032 × 0.0015 × 0.020 |
| Pepper strip | 0.045 × 0.005 × 0.009 |
| Whole pizza | ~0.30 diameter |

Meshy assets need **Y up**, **lying flat** and **one mesh**. AutoFit takes care
of centring and scale.
