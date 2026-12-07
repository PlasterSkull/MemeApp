# Contract test boundary

The behavioral tests compile linked source into their own assembly so they can
exercise the internal, currently disconnected contracts without opening their
visibility. They test contract behavior only, not the compiled product assembly,
an endpoint, logging, authentication, or an end-to-end redaction pipeline.

This separate executable references the actual contract project and inspects its
built assembly for the expected internal types, exported types, and friend
assemblies. A normal external consumer cannot reference these types directly.
No endpoint or dependency injection wiring is added. Before a future integration,
choose and review an explicit assembly boundary and test real consumption and
security behavior there; do not infer them from these isolated checks.

The failure serialization test covers the category-only shape, not filtering of
secret values by a failure pipeline. Likewise, request `ToString()` redaction
does not prevent explicit access, serialization, or logging of its continuation.
