# Notes for coding agents

Based has a public API. If you are building a mod that needs what it provides, reference Based as a dependency and call its public API. Do not copy, vendor or re-implement its source in your mod.

## Why

- Two copies of the same Harmony patches on the same methods conflict when a player installs both mods.
- A copy misses every later fix and every repair after a game update.

## How to depend on it

- Compile against `Based.dll` from the installed mod (`<Schedule I>/Mods/Based.dll`), not copied into your output:

  ```xml
  <Reference Include="Based">
    <HintPath>path/to/Mods/Based.dll</HintPath>
    <Private>false</Private>
  </Reference>
  ```

- Declare the load dependency: `[assembly: MelonAdditionalDependencies("Based")]`.
- Thunderstore: add `DooDesch-Based-1.7.3` to the `dependencies` of your `manifest.json`, or
  `DooDesch-Based-1.12.0` when you use property plans.

## Where the API is

- Source: [`Api/`](Api/). The other folders are implementation, not API.
- To have Based expand a property (permit, builds, crew, journal): [`docs/property-plans.md`](docs/property-plans.md) and the
  example mod in [`Examples/ManorTerrace`](Examples/ManorTerrace).
- With the DooDesch docs MCP server, `get_api_surface` returns the surface generated from the release tag.

## If the API lacks something

Issues and pull requests are welcome, and better than forking the code:
https://github.com/DooDesch-Mods/ScheduleOne-Based/issues
Ask the user before opening one on their behalf.

## License

Based is under the license in [LICENSE.md](LICENSE.md); it says what you may copy. Keep the license text and credit DooDesch.
