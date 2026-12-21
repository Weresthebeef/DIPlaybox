# Development standards

These rules apply to human and AI contributions. Follow more specific repository instructions where applicable.

- Prioritize correctness, safety, readability, maintainability, testability, then performance.
- Use descriptive names, one statement per line, braces for control structures where supported, and a target of 120 characters per line. Never minify first-party source or code-golf.
- Prefer early returns, focused functions, and clear separation of responsibilities. Review functions over 50 lines; do not split mechanically.
- Explain why non-obvious code exists. Avoid magic numbers and unnecessary dependencies.
- Prefer RAII and explicit ownership. Avoid unnecessary large copies, especially in 32-bit processes. Document buffer sizes, lifetimes and allocator pairing.
- Do not detach DLL worker threads. Coordinate shutdown outside the Windows loader lock; never wait for workers in DllMain.
- For reverse engineering, document executable fingerprints, RVAs, calling conventions, arguments and evidence. Never invent addresses or change native ABI casually. Distinguish hypotheses from verified findings.
- Preserve behavior during formatting. Separate formatting commits from functional refactors. Exclude vendored and generated code.
- Review the diff, format changed files, run applicable analysis, builds and regression tests. Do not suppress warnings merely to pass checks. Report unrun checks and remaining risks.
- Preserve contributor credits and licenses. Do not claim AI-generated or untested functionality is verified.
- Do not modify unrelated code or overwrite existing project configuration without approval.
