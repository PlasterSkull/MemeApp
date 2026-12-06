# Gallery filter

## Purpose

Let users narrow the experimental local gallery by media type and tags.

## ADDED Requirements

### Requirement: Select local media type
The gallery SHALL provide an accessible All, Photo, GIF and Video selector, defaulting to All, based on local content type metadata.

#### Scenario: Types
- **WHEN** a user selects Photo, GIF or Video
- **THEN** only respectively image/png or image/jpeg, image/gif, or video/mp4 or video/webm entries are shown.

#### Scenario: All and unknown metadata
- **WHEN** All is selected
- **THEN** every entry is eligible regardless of content type or missing metadata.

### Requirement: Combine filters and reset
The selected type SHALL be combined with the existing all-tags search using AND. Reset SHALL clear the search and select All.

#### Scenario: Combined filters
- **WHEN** a type and multiple search tags are selected
- **THEN** only entries of that type matching every search tag are shown.

#### Scenario: Reset
- **WHEN** the user resets filters
- **THEN** search is empty and All is selected.

#### Scenario: Empty results
- **WHEN** no entries match the active filters
- **THEN** the gallery presents an empty-results message without removing any entries.

### Requirement: Preserve local availability behavior
Filtering SHALL work using local metadata after the existing first online load and SHALL retain safe handling of unavailable originals.

#### Scenario: Missing media
- **WHEN** matching metadata has no available original
- **THEN** the entry remains visible with its unavailable-media message.

#### Scenario: Offline
- **WHEN** a previously loaded library is opened offline
- **THEN** the same type and tag filtering is available without a new network request for filtering.
