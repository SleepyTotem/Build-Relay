# BuildRelay

BuildRelay is a Windows desktop updater that builds Darner from main and LarpCity for Windows Radeon from the highest-versioned **release/amd-vX.Y.Z** branch of [larpcity/larp](https://github.com/larpcity/larp). Each check follows the latest commit on that branch and picks up newer AMD branches automatically. Both builds have independent progress, verification, and logs.

## Install

Download **BuildRelay.exe** from this repository's Releases page. Place it in the directory containing your **game** folder and double-click it. BuildRelay stores its source checkouts and build data in a sibling **BuildRelay** folder and installs Darner in **game**. Existing **darnerbuilder** checkouts are also supported.

BuildRelay checks out LarpCity in **larpcity-larp**. On first install it verifies the SHA-256 of the Windows AMD FULL package from the latest LarpCity release, extracts it into **LarpCity** beside **game**, and copies existing saves and settings from **Larp-AMD** or, if absent, **Larp**. It installs the verified source build at **LarpCity/bin/larp.exe**. Use **LarpCity/configure.cmd** to select the game folder and **series-x.cmd** or **series-s.cmd** to launch.

Building the upstream projects requires Git for Windows, Rust with rustup and Cargo, and Visual Studio Build Tools with the Desktop development with C++ workload. BuildRelay starts its checks automatically on launch.

## Build and release

Run the following in PowerShell from the repository root to compile the single-file GUI with its dashboard embedded.

```powershell
.\Build-Updater.ps1 -OutputPath "$PWD\BuildRelay.exe"
```

Every push to main triggers a Windows build. After verifying the executable and its embedded dashboard, GitHub Actions publishes **BuildRelay.exe** to Releases with the source commit and SHA-256 checksum. The workflow can also be run manually from the Actions tab on main.
