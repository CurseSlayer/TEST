# [TEST]

A 2D tactical military-simulation (milsim) game built from scratch in C# using the **BRUTAL** framework.

## Core Vision & Features
- **Tactical Combat:** Realistic ballistics, suppression, cover mechanics, and localized limb/bleed damage.
- **Character Rigging:** Articulated 2D skeletal rigs with Inverse Kinematics (IK) weapon handling and modular gear sockets.
- **Physics-Driven:** Built on `Brutal.Box2D` for collision, projectiles, and ragdoll physics.

## Tech Stack
- **Language / Runtime:** C# / .NET 10
- **Framework:** [BRUTAL](https://github.com) (`Ahwoo.Brutal.Core`, `Ahwoo.Brutal.Glfw`, `Ahwoo.Brutal.Box2D`)
- **Graphics API:** [Vulkan / OpenGL — pick whichever you choose]

## Getting Started

### Prerequisites
- [.NET 10 SDK](https://microsoft.com)
- Git

### Build & Run
```bash
git clone https://github.com[your-username]/[your-repo-name].git
cd [your-repo-name]
dotnet restore
dotnet run
```

## Project Structure
- `/src` — Core game loop, ECS/systems, rendering, and physics
- `/assets` — Sprites, skeletal rig definitions, audio, and shaders
- `/docs` — Design notes and architecture references

## Roadmap / Current Milestones
- [ ] Window initialization and basic 2D renderer setup
- [ ] Box2D physics world and tile/cover collision
- [ ] 2D skeletal character rig with 2-bone arm IK aiming
- [ ] Ballistics, weapon recoil, and health/bleed system
