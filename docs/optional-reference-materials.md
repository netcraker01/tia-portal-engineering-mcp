---
summary: Guidelines for keeping optional TIA Portal reference projects and libraries outside the delivery bundle.
kind: doc
when: Adding project-specific examples, exported blocks, or reference libraries.
env: tia
---

# Optional reference materials

Reference projects, exported blocks, global libraries, and site-specific
artifacts are intentionally not part of the repository baseline.

Keep them in a separate, access-controlled directory and pass their paths
explicitly to diagnostics or analysis commands. Do not commit credentials,
production projects, PLC exports, know-how protected content, or customer
identifiers.
