# ERA 0.3.0 developer beta

**Published developer beta (`beta-0.3.0`, commit `9dbaa32`).** This build is for developers trying ERA and reporting issues. The CLI version is 0.3.0. The bytecode version is 1.7.

## Get started

Download the installer or portable archive from **[era.aisdop.tech/download.html](https://era.aisdop.tech/download.html)** or **[GitHub Releases (`beta-0.3.0`)](https://github.com/era-eco/era/releases/tag/beta-0.3.0)**. Check the SHA-256 digest against the attached `checksums-sha256.txt`. Follow the [installation guide](INSTALL_EDK.md) and [beginner guide](BEGINNERS_GUIDE.md).

| Target | Installer | Runtime |
| --- | --- | --- |
| Windows x64 | Setup executable | Managed VM |
| Linux x64 | Debian package | Native C VM and OpenBLAS |
| macOS Apple Silicon | Installer package | Native C VM and OpenBLAS |

Run `era --version`, `erac --version` and `era sdk`. Save this example as `report.era` and run `era run report.era`.

```era
use era.data.csv
List of List of String rows = Csv.parse "name,count\nAda,3";
print rows.get(1).get(0), rows.get(1).get(1);
```

Expected output is `Ada 3`. In a project directory, `era load pandas as pd` makes the bundled ERA package available through `use pd`. The bundled implementations cover selected operations. They do not run Python. All 21 packages are also published on [Cosmos Central](https://github.com/era-eco/cosmos-central/releases) — browse them at **[era.aisdop.tech/hub.html](https://era.aisdop.tech/hub.html)**.

## Changes to check when upgrading

- CSV parsing raises `ParseError` for unterminated quotes. A row containing one empty cell now round-trips as `""`.
- Empty stack and deque operations raise `StateError`. Missing map keys raise `NotFoundError`. Review catch clauses that expected an indexing failure.
- Range iteration handles integer endpoints. Statistics distinguish sample and population measures. Test reports return a copy of failures.
- `GraphView` supports shared traversals. Shortest distances reject negative weights even outside the reachable component.
- `Paths.joinWithin` checks lexical containment only. It cannot resolve filesystem links or enforce access control.
- The Forge web starter uses in-process Router dispatch. The experimental HTTP host, ICA containers and Forge CLI are outside this candidate.

Keep a copy of the previous installation and project lockfile until your project passes its checks. Report issues with the operating system, version output, minimal source, exact command and expected and actual output. Remove credentials and private data before sharing.
