---
name: maui-dev-flow
description: Use when investigating or explicitly using experimental MAUI DevFlow diagnostics in MemeApp NativeHost, including native UI and Blazor WebView inspection, and the supporting isolated Aspire and Android workflow.
---

# MAUI DevFlow in MemeApp

Read [the NativeHost guide](references/nativehost-guide.md) before planning or
using DevFlow. It contains the prerequisites, pinned versions, procedures,
historical evidence and limitations. Commands in that guide assume the
repository root unless stated otherwise. Check current project and tool state
rather than assuming historical examples still apply.

The diagnostic target is MAUI NativeHost. The guide also includes Aspire,
server and Android/ADB operations solely as supporting steps for its isolated
diagnostic scenario; it is not a general server, Aspire or project development
guide. Consult the applicable project or Aspire guidance for those operations.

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
