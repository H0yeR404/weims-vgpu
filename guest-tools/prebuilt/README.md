# Prebuilt Guest Tools

## macOS 27 ARM64

`weims-guest-tools-arm64.img` is the ARM64 broker pairing disk.
`Weims-Guest-Tools-ARM64.zip` provides a separate offline installation.
Both include the ARM64 app and an uninstaller.
Manager and the CLI verify both formats with the manifest embedded in Weims.Core
before insertion. The controller uses its read-only Files disc for the ZIP. The Intel broker
only offers versioned helper TARs. See [installation](../../docs/arm64.md#guest-tools-on-macos-27).

Run `sh build.sh arm64` from `guest-tools` on a Mac with command line tools
and Python 3. The cross-build uses an existing Darwin SDK (`MACOS_SDK`),
Swift's Darwin resources (`MACOS_SWIFT_RESOURCES`), Clang, ld64.lld and
rcodesign. It reuses the icon in the verified Intel archive. The ARM64 build
has its own bundle ID and ad-hoc signature. It needs no project signing key.
On Linux, building the pairing disk also needs xorriso and fsck.hfsplus.
Copy the ARM64 ZIP and IMG from `build/arm64` here and update their two
lines in `SHA256SUMS`. Keep the Intel image and helper archive intact.
Run `python3 Tests/arm64.py` on Linux with Clang to test title-bar geometry,
the mouse callback with mock services, the ZIP and the simulated installer
lifecycle. Rebuild Windows binaries to embed the updated hash.

## Intel install disk

`weims-guest-tools.img` is the install disk that Weims Manager plugs into a running VM when the user
clicks **Install Guest Tools**. It is a raw 8 MiB disk image with one HFS+ volume that holds
`Install Weims Guest Tools.app` (the helper, which installs itself when started under that name) and
`Uninstall Weims Guest Tools.command`.

`weims-guest-tools-helper-<version>.tar` is the helper alone. The broker sends it to a helper in a
guest that runs an older version; that helper installs it only if it is signed like itself.

Both are kept here because they can only be built on macOS, while Manager is built on Windows.
`manager/build.ps1` checks every file named in `SHA256SUMS` and copies it next to Manager.

The image is the same for every VM. What is specific to a VM, its one-time pairing code, is given to
the disk as its USB serial number when it is plugged in; nothing is written into the image.

## Rebuilding

On the existing signing Mac with the Xcode command line tools, from the `guest-tools` folder:

```sh
sh make-image.sh      # builds build/weims-guest-tools.img and the DMG
```

Copy `build/weims-guest-tools.img` and `build/weims-guest-tools-helper-<version>.tar` here, remove the
archive of the previous version, and put their two lines from `build/SHA256SUMS` into `SHA256SUMS`.
Two builds of the same sources are not byte-identical: the image carries timestamps and a signature.

## Signature

The app in this image is signed with the project's self-signed certificate "Weims Guest Tools Signing",
SHA-256 fingerprint
`A2:88:2F:B0:AC:93:35:84:04:2C:43:FD:86:50:D9:B4:68:73:A7:A4:B2:CD:27:A7:2B:68:EA:11:AE:77:15:BA`.
The certificate itself (public, no key) is `../signing-certificate.pem`. To check an installed helper
against it in macOS:

```sh
codesign -d -r- "$HOME/Applications/Weims Guest Tools.app"   # prints: ... certificate leaf = H"9d79eabb...2609623"
openssl x509 -in signing-certificate.pem -noout -fingerprint -sha1   # the same 40 hex digits
```

The private key is not in this repository and must never be.

The certificate is not issued by Apple, so Gatekeeper treats the app like any other app from outside
the App Store. The signature exists so that macOS recognises later builds as the same app and keeps
what the user allowed. Builds signed with another key are a different app to macOS.
