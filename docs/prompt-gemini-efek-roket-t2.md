# Brief: launch effects for the Rocket Artillery T2 F1

You are making a Blender demo of the visual effects when this unit fires its rockets. We will later bake your effects into sprite sheets (flipbooks) for the Unity game, so build each effect so it can be rendered on its own.

## The unit

- Model: `blender-assets/fraksi-1/rocket-artillery-f1-t2/F1-T2-animasi-v2.blend`. Use it as reference only and do not change it. Make your own file.
- It is a heavy tracked tank about 9.7 m long, with a launcher box on the rear half. When it fires, the box tilts its front up 27°.
- The front face of the box has 15 tubes in 3 rows of 5. One rocket leaves every 0.2 s, so a full salvo of 15 takes 3 s. The salvo repeats every 20 s.
- The rockets fly out along the box, at 27° above the ground, toward a target 30–200 m away.
- The current file already has simple effects (objects named `FX • kilat`, `FX • pijar`, `FX • semburat` and `FX • jejak`). These are what we want improved.

## Effects needed

1. **Muzzle flash** at the tube mouth for each rocket: a short, bright orange-white flame lasting about 0.15 s.
2. **Backblast** out of the rear of the tube: hot gas and a puff of smoke going backward and down, hitting the deck and the ground behind the tank.
3. **Dust kicked up** from the ground around the tank by the blast. Make it light brown and low to the ground.
4. **Launch smoke cloud**: grey-white smoke that builds up around the launcher during the 3 s salvo, then hangs and drifts for about 6–8 s.
5. **Rocket exhaust and trail**: a small flame at the back of each rocket, and a thin white-grey smoke trail that slowly widens and fades over about 3 s.

## Style

- Natural and dramatic, like a ground war game seen from above.
- Warm orange flames and grey-white smoke.
- No sci-fi glow, no lens flares, no text and no symbols.
- Everything must be original work. Do not copy effects from any existing game.
- It must read well from the strategy camera: high up, about 50–60° looking down, 40–60 m away. Shapes need to be big and clear rather than small and detailed.

## Technical requirements

- 1 Blender unit = 1 metre, 24 fps.
- Put each effect in its own collection, named `FX1 muzzle`, `FX2 backblast`, `FX3 dust`, `FX4 smoke cloud` and `FX5 trail`.
- Each effect must render on its own on a transparent background (Film > Transparent).
- Keep particle counts reasonable. Smoke may use volumetrics or textured cards. Note which you used, because volumes have to be baked into cards before they can go into the game.
- Use one camera at the strategy angle above, plus one close-up camera from the side of the tank.
- Use EEVEE with view transform AgX.

## Deliverables

Put everything in `blender-assets/efek/peluncuran-roket-t2/`:

- `peluncuran-roket-t2.blend`
- A preview video from each camera, covering one full salvo plus 6 s afterward
- One PNG frame from each camera in the middle of the salvo
- A short note listing:
  - each effect's frame range
  - its size in metres
  - its main colours
  - whether it uses volumes or cards
