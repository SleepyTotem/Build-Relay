# BuildRelay

BuildRelay is a Windows desktop updater that builds Darner and ReVictory-RDNA3 from main and Larp for Windows AMD from amd-test. All three builds have independent progress, verification, and logs.

## Install

Download **BuildRelay.exe** from this repository's Releases page. Place it in the directory containing your **game** folder and double-click it. BuildRelay stores its source checkouts and build data in a sibling **BuildRelay** folder and installs Darner and ReVictory in **game**. Existing **darnerbuilder** checkouts are also supported.

Larp uses a separate **Larp** runtime folder beside **game**. On first install BuildRelay verifies and extracts the official Windows AMD FULL archive, then installs the source-built executable as **Larp/bin/larp.exe**. Later source updates replace that executable and preserve the runtime files, settings, saves, and caches. Run **Larp/configure.cmd** to change the game folder. Use **series-x.cmd** for 16 GB or more of VRAM or **series-s.cmd** for 6–12 GB. Upstream shader changes can cause a cache rebuild on the next launch.

Building the upstream projects requires Git for Windows, Rust with rustup and Cargo, and Visual Studio Build Tools with the Desktop development with C++ workload. BuildRelay starts its checks automatically on launch.

## Build and release

Run the following in PowerShell from the repository root to compile the single-file GUI with its dashboard embedded.

```powershell
.\Build-Updater.ps1 -OutputPath "$PWD\BuildRelay.exe"
```

Every push to main triggers a Windows build. After verifying the executable and its embedded dashboard, GitHub Actions publishes **BuildRelay.exe** to Releases with the source commit and SHA-256 checksum. The workflow can also be run manually from the Actions tab on main.
