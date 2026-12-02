# Modern Warfare UI artwork

The old recruit portrait and recruitment job referenced the original `Art/UI/Sprites/Worker.png`, which depicts a zombie. Modern Warfare now uses a human infantry portrait rendered from the supplied Meshy military model. Original scenario artwork is retained separately.

21 sprites are generated under `Assets/_Project/Art/ModernWarfare/UI`: recruit, combat, medic, researcher, anti-tank infantry, the five equipment models, both vehicles, eight structures and the crystal mine. Portraits have profession insignia. The `Resources/ModernUIIcons.asset` catalog holds sprites and the Modern Warfare presentation registry.

Bindings cover unit/building selection portraits, build commands, recruit buttons and queues, career buttons, vehicle manufacture/research, resource indicators and faction selection. A person's selection portrait follows profession changes without requiring deselection. The Modern Warfare catalog also supplies readable names when a retained UI panel still has an original-scenario presentation registry reference.

The side panel uses an opaque backdrop and image buttons; its height follows the existing bottom command dock so it does not cover the minimap. Pointer blocking follows the same rectangle. Buttons retain text and their existing gameplay handlers.

Regenerate via **Tools > Modern Warfare > UI > Generate and apply model icons** outside Play Mode. Prototype scene preparation reapplies existing generated art bindings. Source model replacement requires regenerating the icons. This changes artwork/presentation, not unit statistics or production rules.

Validation artifacts under `Docs/Validation`: `ModernWarfare-ui-art.txt`, `ModernWarfare-ui-playmode.txt`, `ModernWarfare-ui-icons.png`, `ModernWarfare-ui-recruit.png`, `ModernWarfare-ui-medic.png`. The Play Mode fixture disables AI, moves a recruit, selects it, captures the HUD, then injects a Medic profession change to inspect the updated portrait. It does not validate paid career training or resolve the outstanding crowded construction/boarding issue.
