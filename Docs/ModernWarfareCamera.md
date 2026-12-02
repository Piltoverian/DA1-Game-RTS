# Map camera controls

- Hold the middle mouse button and drag to grab the map. A captured drag continues across HUD panels; releasing the button or losing application focus ends it.
- WASD or arrow keys pan relative to the camera. Shift accelerates panning. Keyboard navigation no longer stops because a selection rectangle exists or the pointer is over ordinary HUD panels.
- Wheel over the map zooms. Wheel over the sidebar remains available to scroll its contents.
- Tap and release A, then right-click for attack-move. Holding A to pan left no longer leaves attack-move armed.
- Clicking/dragging the minimap still navigates the camera.

The old camera clamp attempted to keep the entire projected viewport inside the map. At high zoom distances, its padding could reach 49% of map width/depth, leaving only a narrow band where the camera could move. The new clamp limits the map-plane focus to the full battlefield with a two-cell outer margin. All four corners remain reachable at every supported orthographic zoom. Pan speed scales with zoom; map/terrain visibility is unchanged.

Camera navigation remains paused during modal menus, faction selection, match ending/restart, text editing and application focus loss. Selection/placement mouse actions retain their own input gates.

Validation: `Validation/ModernWarfare-camera-playmode.txt` records 19 passing navigation assertions in the local scene, with zero runtime errors: all four corners at zoom8/23/60, keyboard movement, Shift acceleration, middle-button press without a jump, drag across the HUD, release and the outer focus boundary. Explicit input samples exercise the real runtime navigation method; physical operating-system input/focus is not simulated. The fixture restores camera position/zoom and exits Play Mode. AI was disabled; gameplay/pathing, PvP and builds are outside this camera change.
