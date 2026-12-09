# DROPZONE

**A modern, local network file-sharing app for Windows.**

DROPZONE makes it easy to send files and folders directly between Windows PCs on the same local network. Discover nearby devices, choose a recipient, and transfer your files with an approval step on the receiving PC.

## Features

- **Nearby PC discovery** — discover other DROPZONE devices on your local network.
- **Direct transfers** — send files and folders between PCs without cloud storage.
- **Receiver approval** — incoming transfers require the recipient's approval.
- **Transfer progress** — monitor transfer activity from the app.
- **Secure transfer design** — TLS-protected TCP connections and SHA-256 integrity verification.
- **File staging** — incoming files are staged before being finalized.
- **Local settings and history data** — application data is stored locally using SQLite.
- **Windows desktop experience** — native WPF interface with a dark visual design.

## Screenshots

Screenshots will be added here.

## Requirements

- Windows 11 (64-bit)
- A local network connection
- DROPZONE installed on each PC involved in the transfer

Both PCs should be connected to the same local network. Windows Firewall may ask for permission for DROPZONE to communicate over the network.

## Installation

1. Open the [Releases](https://github.com/anocch09/DROPZONE/releases) page.
2. Download the latest `DROPZONE-Setup` Windows installer.
3. Run the installer.
4. Follow the installation steps.
5. Launch DROPZONE on both PCs.

> The initial release installer may be unsigned. Windows SmartScreen can therefore display an unknown publisher warning. Only install it if you trust the source of the installer.

## How to use

1. Launch DROPZONE on both Windows PCs.
2. Make sure both devices are connected to the same local network.
3. Open the device selection area on the sending PC.
4. Select the destination PC.
5. Choose or drop the files and folders you want to send.
6. On the receiving PC, review the incoming transfer and approve it.
7. Wait for the transfer to complete.

## Technology stack

- **Language:** C#
- **Framework:** .NET 10
- **Desktop UI:** Windows Presentation Foundation (WPF) and XAML
- **Architecture:** MVVM with CommunityToolkit.Mvvm
- **Database:** SQLite with Entity Framework Core
- **Networking:** UDP device discovery and TCP file transfers
- **Transport security:** TLS
- **Integrity verification:** SHA-256
- **Installer:** Inno Setup

## Project structure

```text
DROPZONE/
├── DROPZONE/
│   ├── Data/
│   ├── Models/
│   ├── Resources/
│   ├── Services/
│   ├── ViewModels/
│   └── Views/
├── DROPZONE.Tests/
├── Installer/
├── DROPZONE.sln
└── .gitignore
```

## Building from source

1. Install Visual Studio with the .NET desktop development workload and the .NET 10 SDK.
2. Clone the repository:

```powershell
git clone https://github.com/anocch09/DROPZONE.git
cd DROPZONE
```

3. Open `DROPZONE.sln` in Visual Studio.
4. Restore NuGet packages.
5. Build and run the `DROPZONE` project.

To run the test suite:

```powershell
dotnet test .\DROPZONE.sln
```

## Privacy

DROPZONE is designed for direct transfers between devices on a local network. It does not require cloud storage or a cloud account for its file-transfer workflow.

## Release

See [GitHub Releases](https://github.com/anocch09/DROPZONE/releases) for downloadable builds.

## License

No license has been added yet. All rights are reserved by the repository owner unless a license is added to this project.

---

**DROPZONE — Drop it. Send it. Done.**
