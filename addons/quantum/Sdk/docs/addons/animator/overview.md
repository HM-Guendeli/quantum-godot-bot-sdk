---
title: Overview
url: https://doc.photonengine.com/quantum/v3/addons/animator/overview
product: quantum
version: v3
language: en-us
description: Quantum’s deterministic animator works by baking information from Unity’s Mecanim Controller. It imports many configurations such as the States, the T
timestamp: 2026-12-04
---

# Overview

## Introduction

Quantum’s deterministic animator works by baking information from Unity’s Mecanim Controller. It imports many configurations such as the States, the Transitions, the Motion clips and so on.

**The main advantage of using it** is that it can control animations to be 100% in sync across machines. Animations will snap to the correct state and clip time accordingly to the predict-rollback. So it provides very accurate tick based animations, which is something that is usually needed on Fighting and some Sports games because the animations should be perfectly in sync between all client simulations.

## Known issues/Limitations

The Animator, as it comes by default, has these known limitations:

1. No support for hierarchical states;
2. When using 2D Blend Trees, it is mandatory to have the blending value between [-1, 1];

## Download - Addon

Download the addon that matches the Quantum SDK version of your project.

### 3.1

<table><thead><th>Version</th><th>Release Date</th><th>Download</th></thead><tbody><tr><td>3.1.1</td><td>Dec 07, 2026</td><td><a href="https://downloads.photonengine.com/download/quantum/quantum-animator-3.1.1.unitypackage?pre=sp">Quantum Animator 3.1.1</a></td></tr></tbody></table>


### 3.0

<table><thead><th>Version</th><th>Release Date</th><th>Download</th></thead><tbody><tr><td>3.0.14</td><td>Dec 07, 2026</td><td><a href="https://downloads.photonengine.com/download/quantum/quantum-animator-3.0.14.unitypackage?pre=sp">Quantum Animator 3.0.14</a></td></tr></tbody></table>
