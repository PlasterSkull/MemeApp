# Proposal

## Why

The experimental Windows gallery needs a way to narrow its existing local library by media type while retaining tag search.

## What Changes

- Add an accessible type selector and reset to the prototype gallery.
- Combine type and all-tags predicates using local metadata, including when originals are unavailable.

## Capabilities

### New Capabilities

- `client/gallery-filter`: Filtering the experimental local gallery.

### Modified Capabilities

None.

## Impact

Client prototype UI and synthetic tests only. No changes to authentication, security, storage, synchronization, or first-online behavior. Issue: https://github.com/PlasterSkull/MemeApp/issues/7.

This is a partial filter-only change, not completion of issue #7 or the MVP. Actual Windows UI behavior and offline reopening after full app and server shutdown and app restart remain unverified. The safe isolated Windows test host and its safety gates in https://github.com/PlasterSkull/MemeApp/issues/8 are mandatory for completing that acceptance. The pre-existing Windows UI runners in the integration base are unsafe and must not be run; they are not part of this change.
