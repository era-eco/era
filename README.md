# ERA

ERA is an AISDOP product: an independent programming language and development ecosystem. The current public beta target is January 1, 2027.

The project includes a Windows x64 AOT compiler prototype, ERA-authored I/O and collection routines, runnable examples, and planning documents. The compiler still uses a C# bootstrap.

## Product areas

- ERA language and independent compiler toolchain (NCC name is provisional)
- Runtime and libraries
- ERA UDE (Unified Development Environment; scope is provisional)
- Developer platform: website, documentation, downloads, tutorials, and releases
- Infrastructure: Vercel frontend and separately hosted Docker backend

## Getting started

See [AGENTS.md](AGENTS.md) for engineering governance and [MASTER_PLAN.md](MASTER_PLAN.md) for the implementation plan. Architecture and product documentation lives under `docs/`; planning and working logs live under `project-management/`.

## Run an example

From Command Prompt in `E:\Era`, build and run an example with:

```bat
run hello_era.era
```

You can leave off `.era` or use the longer form `run era hello_era`.

From PowerShell, prefix the local command with `.` and a backslash:

```powershell
.\run hello_era.era
```

You can leave off `.era`: `.\run hello_era` (without the leading space). PowerShell requires this prefix for commands in the current folder. The launcher looks in `examples\`, writes the native executable to `build\`, and runs it.