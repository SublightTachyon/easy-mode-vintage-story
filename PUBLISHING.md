# Publishing the mods on Vintage Story ModDB

Use the ZIPs already in this repo for the first upload. Create one listing per mod ID, including separate listings for the automatic and selectable editions of Easy Mode Start. All listings can link to this same GitHub repo.

## Choose the upload

| Suggested listing title | Mod ID | ZIP to upload | Side |
| --- | --- | --- | --- |
| Easy Mode Drops | `easymodedrops` | [easymodedrops_1.8.0.zip](easy-mode-drops/easymodedrops_1.8.0.zip) | Server |
| Easy Mode Start | `easymodestart` | [easymodestart_1.0.0.zip](easy-mode-start/standalone/easymodestart_1.0.0.zip) | Server |
| Easy Mode Start for StartingKits | `easymodestartkits` | [easymodestartkits_1.0.0.zip](easy-mode-start/addon/easymodestartkits_1.0.0.zip) | Both |
| Pristine Starting Clothes | `pristinestartingclothes` | [pristinestartingclothes_1.0.0.zip](pristine-starting-clothes/pristinestartingclothes_1.0.0.zip) | Server |
| World Tuning | `worldtuning` | [worldtuning_1.2.0.zip](world-tuning/worldtuning_1.2.0.zip) | Both |

Test each ZIP in a disposable world on Vintage Story 1.22.7 before selecting that version on the release form. Only add other game versions after testing them. Test the two starter editions separately with new characters. On the add-on listing, link to [Starting Kits 1.1.0](https://mods.vintagestory.at/startingkits) and mention its dependencies.

Review the [ModDB upload terms](https://mods.vintagestory.at/terms) before publishing. Upload only your own add-on ZIP and direct players to the original listings for dependency downloads.

## Create a listing and upload the first release

1. Sign in to [Vintage Story ModDB](https://mods.vintagestory.at/) with your Vintage Story game account. Open [Submit a mod](https://mods.vintagestory.at/edit/mod).
2. Enter the name, a short summary, and an English description that explains what the mod changes and how to use it. Choose **Game Mod** as the category, select the side from the table, and add the [GitHub repository](https://github.com/SublightTachyon/easy-mode-vintage-story) in the source field. Save the listing as **Draft**. A draft can be opened by anyone with its link, so share the link when you're ready.
3. Open the saved listing and click **Add release**. In **Files**, upload the matching mod ZIP from the table. Select the tested Vintage Story versions and add a short changelog. Save the release. ModDB reads the mod ID and mod version from the ZIP's `modinfo.json`.
4. Open the **Files** tab and check the displayed version, compatibility tags, and download. On **Description**, click **Edit**, set **Status** to **Published**, and save.
5. Open the published page while signed out and confirm the description, dependency link where applicable, and download are visible. Repeat for each package you want to publish. Add the listing links to the GitHub README after they go live.

[Vintage Story forum walkthrough with screenshots](https://www.vintagestory.at/forums/topic/18633-upload-your-mod-to-the-moddb/)

## Publish an update

1. Keep the same `modid` and increase `version` in the matching `modinfo.json`, for example from `1.0.0` to `1.0.1` for a patch. Rebuild the DLL for code mods and package the updated files with `modinfo.json` at the ZIP root. Include any required `assets/` folder at the root as well. [Vintage Story packaging guide](https://wiki.vintagestory.at/Special:MyLanguage/Mod_Packaging)
2. Test the new ZIP, then use **Add release** on the existing listing. Upload the ZIP, select the versions you tested, and describe what changed.
3. If only the changelog or compatibility tags need correcting, open the existing release through its version number on the **Files** tab and edit those fields. [Editing ModDB releases](https://www.vintagestory.at/forums/topic/18633-upload-your-mod-to-the-moddb/)

If the uploader rejects a ZIP, check that `modinfo.json` is at the root, that the mod ID matches the intended listing, and that the manifest version is new for that mod ID. Renaming the ZIP leaves the manifest version unchanged.
