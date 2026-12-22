# Contributing

Build and test as described in the README, and keep the `packages.lock.json` files up to date. Add a test for each change in behavior.

- **Fans**: changes need tests for old readings, the temperature limit and failure recovery.
- **Interface**: run `tests/ui-check.js` against made-up lights.
- **Speed**: measure before and after, and say how.
- **Hardware**: made-up lights do not prove that a device works. Name the exact model and what you tried.
- **Extensions** for the service run with full rights. Do not add ones that download and run other programs.

Never include names, folder paths, serial numbers or keys.

The `catalog` folder is only used by version 0.1. Please leave it as it is.
