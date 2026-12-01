Implement a smooth, natural-feeling Rubber-Banding (Catch-Up) mechanism for our Unity C# car racing game so that when the player falls far behind, the leading AI racers subtly slow down, allowing the player to catch up without making the AI behavior look unnatural or scripted.

### Requirements:
1. **Track-Progress-Based Distance Calculation:**
   - Do not rely solely on raw 3D Euclidean distance (`Vector3.Distance`), as corners and hairpins can give false readings.
   - Calculate the lead gap using actual race progress (e.g., current lap + checkpoint/waypoint index + distance to next waypoint) between the Player car and each AI car.

2. **AI Speed Throttling (Lead Slowdown):**
   - Define configurable parameters in the Inspector:
     - `catchUpStartThreshold` (distance/progress gap at which AI begins slowing down)
     - `maxGapThreshold` (gap at which maximum slowdown is applied)
     - `maxSpeedReductionPercent` (cap at 15%–20% reduction so AI still drives competitively)
     - `smoothTransitionSpeed` (for smooth interpolation using `Mathf.Lerp` / `Mathf.SmoothDamp` so AI doesn't abruptly brake on straights)
   - When an AI car is ahead of the player beyond `catchUpStartThreshold`, smoothly scale down its target top speed and acceleration based on how far ahead it is.
   - Once the player closes the gap, smoothly restore the AI's normal base top speed.

3. **Optional Subtle Player Catch-Up Assist:**
   - Include an optional toggle (`enablePlayerAssist`) that gives the player a subtle 5%–8% top-speed/acceleration boost when trailing far behind the pack, tapering off smoothly as the player approaches the nearest AI car ahead.

4. **Integration & Clean Architecture:**
   - Create a modular `RubberBandingManager.cs` (or integrate cleanly into the existing AI controller / race manager) with well-commented serialized fields and a debug gizmo/inspector readout showing current AI speed multipliers in real time.
   - Inspect my existing AI controller and waypoint/checkpoint scripts in the workspace first so the integration matches our current architecture without breaking existing physics or steering logic.