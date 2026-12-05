# Phenomena

Source code for **Phenomena**, a collection of three creatures created by DR. NOWHERE
for Lethal Company.

The Thunderstore release includes three independently built plugins:

| Creature | Plugin project |
|---|---|
| The Boiled One | `src/Y4NGZBoiledOne` |
| The Locust | `src/Y4NGZLocust` |
| The Anklager | `src/Y4NGZAnklager` |

Each creature registers through DawnLib, and The Locust uses Y4NGZCore.

## Repository scope

This public repository contains the source tree and an active-project solution.
Compiled DLLs, Thunderstore staging files, runtime asset bundles, private
planning documents, and local deployment output are not included.

## Building

Install the .NET SDK used by the projects, Lethal Company, BepInEx 5, DawnLib,
and Y4NGZCore, then build the solution:

```powershell
dotnet build .\Phenomena.slnx -c Debug
```

The project files use the standard Steam installation and MSBuild defaults on
Windows. You can override local reference locations with MSBuild properties
such as `GameManagedDir`, `BepInExCore`, and `BepInExPlugins`.

Build a single creature by passing its project file instead:

```powershell
dotnet build .\src\Y4NGZBoiledOne\Y4NGZBoiledOne.csproj -c Debug
```

Debug builds compile without deploying. Release builds retain the projects'
local deployment behavior and can be redirected with `DeployTarget`.

## Bugs and feedback

Open an issue with the creature's in-game name, moon and interior, whether the
problem occurred for the host or a client, and the relevant
`BepInEx/LogOutput.log` excerpt.
