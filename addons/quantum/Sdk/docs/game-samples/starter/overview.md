---
title: Overview
url: https://doc.photonengine.com/quantum/v3/game-samples/starter/overview
product: quantum
version: v3
language: en-us
description: Quantum Starter is a beginner game sample for Quantum 3 with three small examples, Third Person Character, Platformer and Shooter, playable in the browser.
timestamp: 2026-11-30
---

# Overview

![](https://doc.photonengine.com/docs/img/quantum/v3/game-samples/starter/QuantumStarter.jpg)

- [**Download Page**](download.md): Download the Quantum Starter Unity project
- [**Getting Started**](getting-started.md): Step-by-step guide to run the sample in the editor and online
- [**Architecture**](architecture.md): Project structure and a code walkthrough of the key game systems


**Quantum Starter** is an entry-level game sample for testing and learning Quantum and for playing multiplayer with friends and colleagues.
It consists of three small independent examples, `Third Person Character`, `Platformer` and `Shooter`, each with its own folder and namespace.
The sample is designed with a simple approach and understandable code in mind, so it is accessible for beginners while still respecting Quantum best practices.
All scripts are commented.

The same three examples exist for Photon Fusion as a Client Host and a Shared Authority project, see [Fusion Starter](https://doc.photonengine.com/fusion/v2/game-samples/fusion-starter/overview.md).
For help deciding between Quantum and Fusion for your project, check out [Photon Quadrant](https://doc.photonengine.com/fusion/v2/getting-started/fusion-choose) or contact our support team.

![Platformer example](https://doc.photonengine.com/docs/img/quantum/v3/game-samples/starter/Platformer.jpg)

*Platformer example*

![Shooter example](https://doc.photonengine.com/docs/img/quantum/v3/game-samples/starter/Shooter.jpg)

*Shooter example*

## Play Now

Play the WebGL build below and test how everything stays smooth even under poor networking conditions.
To play together, everyone enters the same room name.

[Quantum Starter](https://itch.io/embed-upload/20964278?color=333333)

## Features

- Platformer game loop: collect 10 refreshing coins, cross falling platforms and reach the flag to win the round
- Shooter game loop: shoot flying chickens and other players with a hitscan weapon, become the best hunter and respawn after dying
- Character movement with the [KCC](../../addons/kcc/overview.md) addon and animations driven by the predicted KCC state
- Physics triggers, collision callbacks and dynamic bodies in the Platformer and line casts in the Shooter, see [Physics](../../manual/physics/overview.md)
- One [SystemsConfig](../../manual/quantum-ecs/systems.md#systemsconfig) per example that enables only the systems the example needs
- Matchmaking with a custom room property per example, see [Starting a Session](../../manual/game-session/starting-session.md)
- Smooth player views with the [Exponential Decay](../../manual/entityview.md#exponential-decay) interpolation mode
- Input System package with keyboard and mouse, gamepad and on-screen touch controls
- [Multiplayer Play Mode](../../manual/mppm.md) support for testing several clients without a build

## Third Party Assets

The **Quantum Starter** sample uses the following third party assets:

- [Starter Assets: Character Controllers | URP](https://assetstore.unity.com/packages/essentials/starter-assets-character-controllers-urp-267961) by Unity under the [Unity Companion License](https://unity.com/legal/licenses/unity-companion-license)
- [Starter Kit 3D Platformer](https://github.com/KenneyNL/Starter-Kit-3D-Platformer) by [Kenney](https://www.kenney.nl/) under the [MIT License](https://opensource.org/license/mit)
- [Starter Kit FPS](https://github.com/KenneyNL/Starter-Kit-FPS) by [Kenney](https://www.kenney.nl/) under the [MIT License](https://opensource.org/license/mit)
- [Board Game Icons](https://www.kenney.nl/assets/board-game-icons) by [Kenney](https://www.kenney.nl/) under the [CC0 license](https://creativecommons.org/publicdomain/zero/1.0/)
- [KayKit Prototype Bits](https://kaylousberg.itch.io/) by [Kay Lousberg](https://www.kaylousberg.com) under the [CC0 license](https://creativecommons.org/publicdomain/zero/1.0/)
- [Ultimate Monsters](https://quaternius.com/packs/ultimatemonsters.html) by [Quaternius](https://quaternius.com/index.html) under the [CC0 license](https://creativecommons.org/publicdomain/zero/1.0/)

Please read the [UCL license terms](https://unity.com/legal/licenses/unity-companion-license) carefully before downloading and using the Starter Assets.
