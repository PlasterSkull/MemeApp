# ActualLab.Fusion

Reactive caching library. `[ComputeMethod]` results are cached and dependencies
are tracked; mutations of underlying non-Fusion data need appropriate explicit
invalidation. Propagation and re-observation depend on configuration. See the
[target architecture proposal](target-structure.md) for boundaries and limitations.

For coding patterns see: `docs/knowledge/code-style/fusion/README.md`
