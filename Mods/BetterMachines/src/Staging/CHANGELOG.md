### v1.2.2

- Detect the belt renderer's geometry group size and original source tier from game IL.
- Append custom belt resources at their actual array offset; recognize existing registrations by asset identity.
- Use the allocated batch array length in rendering, clearing and cleanup loops.
- Select the custom belt tier by its item prototype, not by a shared speed value.
- Fall back to vanilla belt visuals when the layout cannot be safely extended.
- Restore floating CommonAPI and BepInEx package versions; make GameLibs version overridable, defaulting to the latest 0.10.x reference package.
- Verified compilation against DSP 0.10.35.29659 reference assemblies.
- Port tank fill animation patch to FactoryStorage.GameTickTank.
- Initialize MK.IV belt materials and meshes before other prototype changes; release all belt rendering batches.
- Adapt the prebuild belt gizmo patch to the current game IL.
- Retain the original plugin GUID, item, model and recipe IDs.

Confirmed in-game on DSP 0.10.35.29659; other game versions and mod combinations have not been exhaustively tested.


### v1.2.1
- Added Negentropy Smelter upgrade after Plane Smelter (mk3) (Thanks to CheesyCrypto)

### v1.2.0
- Updated to work with recent game versions. (Thanks to https://github.com/CheesyCrypto for fixing the mod)

<details>
<summary>All changes</summary>

### v1.1.4
- Ensure model indexes in old blueprints are migrated

### v1.1.3
- Fix Matrix Lab being unaccessable due to grid index collision.
- Removed modded Chemical Plant Mk.III, as vanilla one has been added. Your built factories will automatically have them replaced, but items in your inventory will not.

### v1.1.2
- Fixed Model ID conflict with new Veges added in game version 0.9.26.12891

### v1.1.1
- Fixed an issue where after loading a save all machines from mod would "dissapear". (They are still in your save file)
- Fixed errors when placing Chemical plant Mk.II

### v1.1.0
- Updated to work with game version 0.9.25.12077 or higher

### v1.0.6
- Fixed update belt logic taking on average 3 times more. Should improve belt performance in big saves greatly.
- Fixed LOD's of Chemical Plant Mk.II and Mk.III shifting slightly.

### v1.0.5
- Fixed README

### v1.0.4
- Fixed that Spray Coater was unaccessable due to grid index collision.
- Repostioned some items around in replicator grid.

### v1.0.3
- Added plugin catergories on Thunderstore page.

### v1.0.2
- Fixed Storage window not changing size when Storage column count is changed in config file

### v1.0.1
- Fixed that liquid tank Mk.II and Mk.III capacity could not be changed via config file

### v1.0.0
- Initial Release

</details>