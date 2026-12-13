---
name: memeapp-devflow
description: Use when investigating or explicitly using the experimental MAUI DevFlow diagnostic in MemeApp NativeHost, including its UI or Blazor WebView inspection.
---

# MemeApp DevFlow

Read [docs/devflow.md](../../../docs/devflow.md) from this skill directory before
planning or using DevFlow. It is the technical source for scope, prerequisites,
versions, procedures, evidence and their limits; check the current project and
tool state rather than assuming historical examples still apply.

- Use only for an authorized diagnostic task, in a trusted environment with
  isolated non-sensitive test data. DevFlow has powerful read/write access;
  loopback alone is not an authentication boundary.
- Check ownership and conflicts for processes, broker, devices, ports and ADB
  mappings before acting. Do not stop or replace another owner's resources, or
  overwrite an existing app or mapping. Stop if ownership is unclear.
- Do not expose diagnostic endpoints, change network security, or publish
  sensitive output. Protect screenshots and logs; follow the source document's
  platform-specific safeguards.
- Obtain explicit confirmation before actions that affect availability,
  networking, access control or external addresses, and before destructive
  actions. Loading this skill or reading examples does not authorize running
  DevFlow, installing tools, starting infrastructure or altering data.
- Report what was actually checked and its limitations; do not present examples
  or prior evidence as a fresh successful test.
