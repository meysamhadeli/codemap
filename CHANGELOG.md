# Changelog

All notable changes to codemap will be documented here.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). Releases are drafted from merged pull requests and published from GitHub.

## Unreleased

### Added

- Creates the default global `codemap.json` on first run when it is missing.
- Added `usePatch` (default `false`) to the global configuration. When `true`, plain `codemap` uses the Patch Skill and prints patch context to stdout.
- Added `instructionPath` (`--instruction`) to prepend a custom instruction file to the output.
- Added `headerText` (`--header-text`) to add header text at the top of the output.
- Added `truncateBase64` (`--truncate-base64` / `--no-truncate-base64`) to replace long base64 runs.
- Added top-file and empty-directory summaries to Markdown, XML, JSON, and plain output.
- Added `codemap mcp`, a Model Context Protocol server over stdio exposing `pack_codebase`.
- Added `~/.codemap/skills` as a user-global skill search root.

### Changed

- Patch output is now a bash script (`.sh`) instead of a unified Git diff. `codemap -a` previews the script, requests one approval, and runs it with `bash` from the repository root.
- Removed the `--patch` / `-p` flag. Patch mode is enabled only by `"usePatch": true` in the global configuration.
- Removed the `-a` / `--apply` command. Patch scripts are run directly with `bash` from the repository root.

- Made `codemap config` the only configuration writer; it creates the global `%USERPROFILE%/.codemap/codemap.json` file with defaults and ignores repository config files.
- Exposed global `includePatterns` and `excludePatterns` in the generated configuration, including default exclusions for `bin` and `obj`.
- DevSkim findings are redacted as `***`; security findings no longer remove files from output.
- Changed the default output mode from file to clipboard; file output remains available with `--output-mode file`.

### Added

- Initial codemap core, CLI, output formats, filtering, transformations, and tests.
- Added short aliases for primary CLI options, including help, version, format, output, remote, config, include, exclude, and max file size.
- Added `-t` for `--token-budget` and `-w` for `--watch`.
- Added `stdout` and `clipboard` subcommands for file-free output.
- Added `-s` and `-c` aliases for `stdout` and `clipboard`, using TextCopy for cross-platform clipboard support; `--config` is now long-only.
- Added JSON configuration, ignore files, Git metadata, remote input, watch notifications, security scanning, size limits, and split output.
- Added `--patch` mode for producing Markdown context with Git diff generation instructions.
- Added explicit patch application workflow with preview and per-file approval.
- Changed patch application to standard Git diffs with `--apply` / `-a`, Git preflight validation, and per-file approval.
- Added unified `--skills` / `-s` loading for named project or user Skills and explicit Skill files.
- Added GPT-4-compatible token counting, per-file token metadata, `.ignore` and negation support, binary-file skipping, security-based file exclusion, and richer output summaries.
- Added GitHub Release Drafter configuration and workflow for categorized release notes, semantic version labels, and NuGet installation instructions.
