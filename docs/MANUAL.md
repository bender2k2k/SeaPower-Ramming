# Ramming & Collisions 1.1.5 for Sea Power

Source code: https://github.com/bender2k2k/SeaPower-Ramming

Solid hulls, collision damage and a Ram order for vessels and submarines.

## Files

- `RammingCollisions.dll`: the mod (BepInEx plugin, loaded by Anchor Chain).
- `_info.ini`, `thumbnail.jpg`, `README.md`.

## Requirements

- Anchor Chain and its preloader (the preloader is not installed by the Workshop).
- Sea Power 0.9.2.
- Optional: Sinking Variety 0.4.1 or later, for ships breaking in two when rammed amidships.

## Installation

1. Install the Anchor Chain preloader and subscribe to Anchor Chain.
2. Subscribe to this mod and enable it below Anchor Chain in the Mods menu.
3. Restart the game. If you also have a copy in `BepInEx\plugins`, keep only one.

## Why

The game moves ships kinematically and keeps them on the sea plane: when two hulls overlap, Unity's physics can only separate them vertically, so the lighter ship is pushed under water and comes back up once the other has passed. There is no collision damage at all (not even for running aground). The AI's collision avoidance prevents most contacts, but not under direct control, in crowded formations or when someone wants to ram.

## Collisions

- Every vessel and submarine is checked against every other: an oriented box around each hull on the sea plane, plus a vertical test (a submerged submarine passes under surface ships).
- Physics contacts between hulls are switched off as ships come close, and the collision is resolved by the mod on the sea plane: position correction weighted by mass, an impulse with little bounce (restitution 0.1), the fore-and-aft part going into the ship's speed and the sideways part into a drift that dies out in the water (`LateralDragSeconds`), plus a turn from the off-centre impulse (`YawDragSeconds`).
- Damage once per contact (a new contact after 2 s apart counts again). Energy absorbed E = ½ μ v² (1 − e²), with μ the reduced mass and v the closing speed.
- Shares: bow into a side 25% to the bow (`BowShare`), 75% to the side; bow to bow and glancing contacts 50/50. A strike counts as "bow" when the contact is in the forward 30% of the hull and the bow is heading into it.
- Damage power = `PowerPerMJ` · E[MJ]^`EnergyExponent` · `ShipDamageScale`, on the same scale as warhead Power (FAB-250 = 30, Harpoon = 45, Mk 48 = 68). Above `SplitPower` it is spread over up to 5 hits with the same equivalent total: along the stem for the bow, along a gash as long as the other ship's beam (or more) for the struck side. The hits go through the game's own blast model at the waterline: flooding and systems; fires only with `CollisionFires = true` (then above power 60), otherwise the game's own fire roll is skipped for collision hits.
- Below `MinEnergyMJ` a contact is a harmless bump.
- Wrecks stay solid until they sink below the keels; contacts with wrecks cause no damage.

## Ram order

- Right-click your ship or submarine → **Ram...**, then right-click the enemy ship on the tactical map. Esc or middle click cancels the selection.
- The ship leaves her formation, goes to full speed under direct control (the status shows *Ramming target*), and steers for an intercept. If that would be a stern chase and she is clearly faster (1.25 × the target's speed + 3 kn), she first takes a position ahead of the target on her own side, then turns in for a beam strike.
- Collision avoidance is off for the rammer (she rams friends in her way too); the target keeps avoiding.
- The order ends: at a bow strike or a contact of at least `EndEnergyMJ` (the ship then goes to `TelegraphAfterImpact`); with a commander's cease fire (X key, formation cease fire, return to formation); with **Cancel ram** in the menu; with a new course ordered by someone else; after `ShipRamTimeoutMinutes`; or when one of the two is lost. The AI's own internal cease fires do not end it.

## AI

`AiRamMode`:
- `Off`.
- `Desperate` (default): a warship of a non-player side with weapons free and no usable anti-surface weapon left (loaded or in the magazines) rams the nearest known hostile ship within `AiShipRamRangeNm`, if her displacement is at least `AiShipMassRatio` of the target's.
- `Aggressive`: also armed ships closer than `AiAggressiveRangeNm` to a hostile ship.

## Breaking in two (with Sinking Variety)

When a ship is struck by a bow amidships (within `MidshipFraction` of her length from the middle) and sinks within `WindowSeconds`, Sinking Variety is told she was rammed: chance `Chance` × min(1, power / threshold), with threshold = `PowerFor4000t` · √(displacement / 4000 t); cut at the point of impact. With Sinking Variety 0.4.1+ and `Immediate = true` she is torn apart at once, without explosion; with older versions she breaks late. All other sinkings are left to Sinking Variety.

## Configuration

`BepInEx\config\com.silvio.seapower.ramming.cfg`

| Section | Option | Default |
|---|---|---|
| General | Enabled, VerboseLog | true, false |
| Collisions | ShipCollisions | true |
| | PowerPerMJ, EnergyExponent, ShipDamageScale | 2.8, 0.75, 1.0 |
| | MinEnergyMJ, Restitution, BowShare, SplitPower | 0.5, 0.1, 0.25, 40 |
| | LateralDragSeconds, YawDragSeconds | 6, 5 |
| | CollisionAlerts, CollisionEffectAmmo | true, usn_cal_127mm |
| BreakInTwo | Enabled, PowerFor4000t, Chance, Immediate | true, 100, 0.95, true |
| | MidshipFraction, WindowSeconds | 0.3, 20 |
| Ram | EndEnergyMJ, ShipRamTimeoutMinutes, TelegraphAfterImpact | 50, 30, 1 |
| AI | AiRamMode, AiShipRamRangeNm, AiAggressiveRangeNm | Desperate, 4, 1.5 |
| | AiCheckSeconds, AiShipMassRatio | 20, 0.6 |

## For modders

`RammingCollisions.RamApi` (ApiVersion 1): `Ram(rammer, target)`, `Cancel(rammer)`, `IsRamming(rammer)`, `TargetOf(rammer)`, `CanRam(rammer, target)`, event `Collision(a, b, energyMJ)`. Reach it by reflection to keep the dependency optional: `Type.GetType("RammingCollisions.RamApi, RammingCollisions")`.

## Compatibility

- All surface ships and submarines, modded ones included. Saves are not modified.
- Aircraft and helicopters are not affected.
- Identify Expanded's "ram" is a policing action within 0.15 nm, not a collision: both can be used.
- Multiplayer: not tested; only the PC that controls a ship acts on it.

## Known limitations

- Hulls are boxes: fine bows touch a little early.
- The Ram target is picked on the tactical map, not in the 3D view.
- Ships overlapping at mission start are pushed apart quickly.

## Diagnostics

`BepInEx\RammingCollisions\RammingCollisions.log`, cleared at every game start: every collision (closing speed, energy, bow strike, shares), every damage with the ship's integrity and flooding before and 3 s after, ram orders and how they ended. `VerboseLog = true` adds hull sizes and the guidance of ramming ships. Please attach it to bug reports.

## Version history

- **1.0.0**: first release.


## Rams, wooden hulls and the ram as a weapon (1.1)

Optional keys in a `[Ramming]` section of the unit's ini:

```
[Ramming]
RamFactor=12       // bronze ram: bow strikes x12, own bow damage /12; a ram strike is never a harmless bump
HullStrength=0.5   // wooden hull: collision damage x2 (1/HullStrength)
```

New setting: `[Collisions] CollisionFires` (default false).
- `RamWeapon=<ammunition>`: the ram is one of the ship's weapons. Firing that ammunition at a ship orders the ram (nothing is launched); the weapons panel shows 1 round when ready and 0 while a ram is under way; cease fire cancels it; the AI fires it like any weapon. Ships with this key have no "Ram..." menu entry.
- The hull outline is clamped to the `Beam` declared in `[General]` when the model measures wider (oars, rigging, crew).
- Two rams meeting bow to bow: no ram bonus, but each bow takes √RamFactor times the other's power.
- API: `HoldCourse(rammer, seconds)` keeps the rammer on her present course instead of re-aiming.

## 1.1.5 changes

- New for other mods: `RamApi.SuspendCollision(a, b, seconds)`. Two ships made fast together (Boarding Parties 1.3) no longer push and turn each other.

## 1.1.4 changes
- Merchantmen are never sent to ram (`AiRam.IsMerchant`): `[AI] Role=Cargo` or `Civilian` in the unit's ini, or a ship built with no weapon systems and no ram (`RamFactor` <= 1, no `RamWeapon`). Warships with no ammunition left still ram.

## 1.1.3 changes
- Ram steering reworked: the collision course is worked out from the bow (the ram) and, close in, with the speed the ship is really making.
- Removed the last-moment change of aiming point that made a well-aimed ram jink a few metres ahead or astern.
- Over the last ship length the helm is held steady; after a miss a new attack is worked out.

## 1.1.2 changes
See the version history above and the Workshop change notes: ram weapon, head-on rams, no self-damage from the collision blast, beam-attack station scaled to the ship, hull from the declared beam, clean hand-back of control after a ram (CourseCommand cleared).
