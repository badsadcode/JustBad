# JUST BAD

*Everybody wants to save the country. Nobody agrees what it should become.*

Game Design Document | Bad Ideas | Concept v1.0

## 1. Game overview

| Category | Design |
|---|---|
| Genre | Open-world third-person action sandbox |
| Engine | Godot 4.7.2, C#, Forward+ |
| World | 64 × 64 km fictional archipelago |
| Perspective | Third-person, optional first-person |
| Campaign | Single-player, nonlinear |
| Expansion | Optional cooperative multiplayer later |
| Tone | Political action thriller with dark humour |
| Graphics | Stylised characters and geometry with realistic lighting and materials |
| Core systems | Physics, destruction, vehicles, factions, territorial control |
| World simulation | Persistent, independent of player actions |

Retain the freedom, spectacle and emergent chaos of open-world action sandboxes while establishing an original identity, political landscape, characters, traversal mechanics and living world. Do not copy existing games' characters, stories, maps, assets, dialogue or missions. JUST BAD should feel like a complete commercial game, not a technical demonstration.

## 2. Setting: The Vardessa Archipelago

A fictional subtropical island nation that became wealthy through shipping, mining, energy production and its strategic position along international trade routes.

Twenty years ago, Vardessa was a popular tourist destination. Today, its luxury resorts sit alongside military checkpoints, abandoned construction projects, industrial complexes and impoverished villages.

Following a devastating financial crisis, the government signed an agreement with a multinational corporation promising economic recovery. Instead, the corporation gradually acquired control over the country's ports, telecommunications, energy infrastructure and private security forces.

The elected government still exists, but its authority is increasingly ceremonial. Meanwhile, armed resistance movements are emerging across the islands. Some genuinely want independence. Others see an opportunity to seize power.

## 3. Protagonist: Adrian Vale

A 39-year-old former military rescue pilot and independent recovery specialist.

Adrian was born in Vardessa but left the country years ago. He now makes his living recovering personnel, equipment and valuable cargo from politically unstable regions.

He is neither a revolutionary nor a patriotic superhero. He is competent, resourceful, sarcastic and considerably better at getting into trouble than getting out of it.

He returns to Vardessa after receiving a fragmented emergency transmission from his estranged sister, a civil engineer investigating irregularities in the national infrastructure network. She has disappeared.

Her investigation reveals **Project Breakwater**, a secret agreement that would give a private corporation permanent control over the country's critical infrastructure under the guise of national security.

Adrian initially wants to find his sister. Gradually, his actions begin changing the future of the entire country.

## 4. Major factions

Rather than having one evil dictator and one universally friendly resistance movement, introduce competing factions.

| Faction | Motivation | Behaviour |
|---|---|---|
| Vardessan National Guard | Preserve government authority | Military patrols, checkpoints, territorial defence |
| Meridian Consortium | Protect commercial interests | Private military units, surveillance, industrial security |
| Free Vardessa Front | National independence | Guerrilla operations, sabotage, recruitment |
| Coastal Brotherhood | Profit and regional autonomy | Smuggling, piracy, black-market trade |
| Civic Coalition | Restore democratic government | Civilian intelligence, underground networks |
| Independent communities | Survive the conflict | Local defence, trade, cooperation |

Every faction has leadership, resources, relationships, territory and objectives. They can fight each other without the player's involvement. Build upon the living-world simulation ideas explored in Dead Recon and inspired by Boiling Point: Road to Hell, without copying its content.

## 5. The open world

The archipelago should be enormous, geographically diverse and handcrafted around procedurally generated geography.

| Region | Environment |
|---|---|
| Port Aurora | Dense coastal capital, harbour and financial district |
| The Green Spine | Jungle-covered mountain range |
| Isla Brava | Agricultural villages and plantations |
| Red Basin | Open-pit mines and industrial infrastructure |
| Saint Orlan | Luxury resorts, marinas and coastal mansions |
| Northern Reach | Cliffs, forests and military installations |
| The Forgotten Keys | Smaller islands, wrecks and smuggler hideouts |
| Cape Meridian | Corporate headquarters and restricted facilities |

The world includes functioning road networks, airports, railways, bridges, tunnels, dams, power stations, villages, cities and accessible building interiors.

Not just locations designed for combat. Places that feel like they existed before the player arrived. There should be fishermen, tourists, farmers, commuters, police officers, delivery drivers and construction workers.

A country, not an oversized shooting range.

## 6. Signature mechanics: The Recovery Rig

Adrian carries a modular industrial recovery system adapted from rescue equipment. It features a powered cable winch, interchangeable anchors, a personal lifting system and remote attachment controls.

The player can use it to:

- Traverse buildings, cliffs and difficult terrain.
- Connect physical objects together.
- Recover overturned vehicles.
- Tow abandoned equipment.
- Move environmental obstacles.
- Rescue stranded NPCs.
- Create improvised physics contraptions.
- Attach cargo to aircraft and helicopters.

Combined with parachutes, climbing, swimming, diving and vehicles, it becomes a versatile sandbox tool rather than just a weapon.

It should be possible to spend an entire evening doing completely ridiculous things with a tractor, a helicopter and three shipping containers.

## 7. Physics and destruction

Physics should be one of the central selling points. Objects should have meaningful mass, momentum, collision responses and physical connections.

| System | Functionality |
|---|---|
| Vehicles | Suspension, traction, collisions, component damage |
| Structures | Modular damage, structural failure, partial collapse |
| Ropes | Tension, slack, winching, breakage |
| Explosions | Impulses, debris, secondary environmental effects |
| Water | Buoyancy, waves, floating objects |
| Characters | Ragdolls, physical reactions, procedural animation |
| Environment | Breakable fences, windows, props, utility poles |
| Infrastructure | Persistent damage and gradual reconstruction |

Not every building needs to be fully destructible. Important structures can use pre-fractured modules, structural states and physics-enabled sections.

The goal is convincing, entertaining destruction without bringing the CPU to its knees.

## 8. A genuinely living country

Every settlement has a simplified economic and political simulation.

Destroying a bridge affects traffic. Interrupting electricity affects businesses and security installations. Damaging a port disrupts faction supplies. These consequences should extend beyond the immediate mission.

Factions can dispatch convoys, repair infrastructure, reinforce positions, lose territory, negotiate temporary alliances and retaliate against rival groups. Civilian activity responds to local stability.

A previously peaceful town could become occupied while the player is exploring another island.

Liberation is not accomplished by destroying five red objects and watching a flag change colour. What happens after a faction leaves is equally important.

## 9. Campaign structure

| Act | Title | Story |
|---|---|---|
| I | Homecoming | Adrian returns and begins searching for his sister. |
| II | Fault Lines | He discovers competing factions and the nature of Project Breakwater. |
| III | A Country Divided | Open conflict erupts as the corporate agreement becomes public. |
| IV | The Price of Freedom | Allies reveal their real intentions and the country approaches collapse. |
| V | The Morning After | The player determines who controls Vardessa and what survives the conflict. |

The campaign features directed cinematic missions, character-driven conversations, open-ended objectives and multiple endings determined by faction relationships and major decisions.

The world remains playable after the ending.

## 10. Activities outside the campaign

The player should always have something to do without advancing the main story.

Vehicle recovery contracts, cargo transportation, mountain rescues, smuggling, treasure hunting, aerial photography, racing, diving expeditions, bounty hunting, exploration, intelligence gathering and independent faction operations.

Abandoned facilities, underground complexes, crashed aircraft and shipwrecks provide environmental storytelling.

Introduce **safehouses and hangars** where the player can store equipment, customise vehicles, review intelligence and interact with recurring characters.

Sometimes you should be able to forget about the revolution entirely and just fly a seaplane between islands.

## 11. Art direction

Replace the original prototype characters with the new BadCharacters identity. Rather than attempting photorealistic human characters, embrace recognisable stylised geometry while making the surrounding world physically convincing.

**Stylised geometry. Realistic light. Cinematic presentation.**

Rendering targets:

- PBR materials and physically based lighting.
- Volumetric clouds and atmospheric fog.
- Dynamic time of day and weather.
- Screen-space reflections and ambient occlusion.
- Scalable global illumination.
- Cascaded shadows.
- Ocean shaders with shoreline foam.
- Wind-responsive vegetation.
- Wet surfaces during rainfall.
- Cinematic colour grading, particles and motion blur.
- Seamless transitions between gameplay and cutscenes.

Visual reference: rectangular BadCharacters standing on a rain-soaked airfield at night, surrounded by puddles reflecting runway lights, with a helicopter emerging from volumetric fog. That contrast should become the visual signature of JUST BAD.

## 12. Presentation and cinematic systems

JUST BAD should feel like a complete commercial game from the moment it launches, not a prototype menu with three buttons floating over a grey background.

The main menu could feature a live-rendered coastal airfield at sunset. Aircraft, ground personnel, wind, distant ships and changing weather continue moving behind the interface.

The game should include a cinematic opening, proper character introductions, directed camera sequences, subtitles, facial and body animation, contextual radio conversations, an animated world map, mission briefings, save slots, accessibility options and comprehensive graphics settings.

Cutscenes should preferably be rendered in-engine using the actual characters, equipment and locations.

## 13. The Bad Ideas ecosystem

| Repository / tool | Purpose |
|---|---|
| BadCharacters | Characters, clothing, skeletons and animations |
| BadGun | Weapon models and modular equipment |
| NoorArchitect / Noor building tools | Architecture, settlements and interiors |
| NoorRoads | Road networks and intersections |
| BadZoo | Wildlife and domestic animals |
| The River | Rivers and water-rendering references |
| Dead Recon | Faction AI and world simulation references |
| BadStructures | Bridges and infrastructure, where available |

Repository owner: [badsadcode](https://github.com/badsadcode/).

All external repositories must be treated as **read-only dependencies or implementation references**. Inspect their existing capabilities and interfaces. Do not modify their source code to accommodate JUST BAD. Game-specific functionality belongs inside JUST BAD. If necessary, implement adapters inside the game project.

No sacrificing the asset-generation ecosystem for the sake of one game.

## 14. Development milestones

| Milestone | Deliverable |
|---|---|
| 1 | World streaming, terrain, ocean and rendering |
| 2 | Character controller, animation and camera |
| 3 | Vehicles, aircraft and physical interaction |
| 4 | Recovery Rig and cable physics |
| 5 | Architecture, settlements and infrastructure |
| 6 | NPCs, factions and persistent world simulation |
| 7 | Combat, damage and destruction |
| 8 | Mission and cinematic systems |
| 9 | Campaign, dialogue and characters |
| 10 | Activities, progression and exploration |
| 11 | Menus, audio, optimisation and polish |

The first playable vertical slice should contain a small island with a village, military installation, harbour, airfield, civilian population, several vehicles and competing factions.

All the core systems should interact within one environment before expanding them across the archipelago.

## 15. Design status and implementation constraints

This document is a creative foundation rather than a verified technical specification. The setting, protagonist, factions, campaign premise and Recovery Rig are original proposed concepts. The 64 × 64 km world is a proposed target, not a validated performance budget.

Validate the actual Godot version, rendering and physics capabilities, and existing repository APIs before committing to implementation. Effects not provided natively may require custom shaders or alternative techniques. The full campaign still requires mission-level writing, dialogue and character development. Preserve the ambition of the design while validating scalability through the vertical slice.

The long-term objective is to bring the Bad Ideas ecosystem together in one cohesive, original open-world game.
