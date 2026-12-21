# Security Policy

## Reporting a Vulnerability

**Please do not report security vulnerabilities through public GitHub issues, discussions, or pull requests.**

Report vulnerabilities privately using **GitHub Private Vulnerability Reporting** on the ERA repository:

- **GitHub Security Advisories:** <https://github.com/era-eco/era/security/advisories/new>

If you cannot access GitHub Private Vulnerability Reporting, use the fallback contact below:

- **Security contact email:** `TODO (product owner)`
- **PGP key (optional):** `TODO (product owner)`

## What to Include in a Report

To help reproduce and triage the issue quickly, please include:

- Affected component (for example `erac` compiler, `era` EVM runtime, `.erab` loader/validator, Space/Nebula manifest or SHA-256 verification, UDE/LSP, or packaging scripts)
- Version, tag, or commit hash (output of `era --version` and `erac --version`, or `git rev-parse HEAD`)
- Operating system and runtime (`.NET 10` SDK or Windows `.NET Framework 4.0`)
- Minimal steps to reproduce (for example a small `.era` source file, `.erab` input, or manifest)
- Observed impact and any suggested mitigation or fix, if you have one

## Supported Versions

ERA is currently in pre-beta (`0.x`) development toward a January 1, 2027 public beta target:

| Version / Branch | Security Updates |
|---|---|
| `preview-0.2` (active development branch) | Supported |
| `v0.3.0` (latest preview release) | Supported (`TODO (product owner)` confirm backport policy) |
| `< 0.3.0` (`v0.1.0`, `v0.2.0`) | Not supported |

## Response and Disclosure Process

- **Initial acknowledgement target:** `TODO (product owner)`
- **Status update / triage target:** `TODO (product owner)`
- **Coordinated disclosure window:** `TODO (product owner)`

Please keep vulnerability details confidential until a fix or mitigation is published and disclosure timing is agreed with the maintainers.

## Security Expectations for Contributors

- Never commit secrets, credentials, API tokens, private keys, or personal data (see [AGENTS.md](AGENTS.md)).
- Keep `.erab` validation bounds, SHA-256 package verification, and `--no-experimental --frozen` production restrictions intact when modifying loader or package code.
