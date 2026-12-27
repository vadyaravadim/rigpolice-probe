# BIOS catalog

`rigprobe init` uses this catalog to open the right BIOS download in the browser and to check the SHA-256 of the image. It holds links to vendor sites,
never the images. A release of Probe includes the catalog as it is at that moment.

## What belongs here

- Desktop boards from MSI, ASUS, ASRock and Gigabyte with socket AM5, LGA1700 or LGA1851.
- BIOS versions built in 2025 or later.
- Direct `https` links to a `.zip` on the vendor's own site, without `?` parameters.

All JSON files together must stay under 2 MB. A test checks these rules. For boards and versions outside them, `rigprobe init`
opens the vendor support page instead.

## Add a BIOS version

You need PowerShell 7.4 or later and the .NET 10 SDK. Copy the download link from the support page of the board, then run in PowerShell:

```
./tools/Update-BiosCatalog.ps1 -Socket AM5 -Url https://download.gigabyte.com/FileList/BIOS/example.zip
```

`-Url` takes several links separated by commas. The script downloads each file, reads the board, version and date from the image,
and creates or updates one file per board. Do not edit these values by hand. Then open a pull request that changes only
these files: in pull requests from forks, CI refuses other changes beside them. It downloads only the
added or changed images and compares every value except `socket`, which the reviewer checks.
A weekly job checks that all links still work.

MSI boards are matched by the code in brackets, such as `MS-7E13`, because one image can serve several models.
ASRock images do not state the release version, so it comes from the file name.
