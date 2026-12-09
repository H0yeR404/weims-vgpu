# libusb-win32 driver (libusb0.sys)

USB passthrough (`Weims.Usb`) puts this driver under a USB device while a VM has the device, as an upper
filter, and takes it away again when the VM gives the device back. It is the only file Weims places in
`System32\drivers`, and only for that time.

- **What:** `libusb0.sys` for amd64 from libusb-win32 1.4.0.2, unchanged. It carries Microsoft's
  hardware compatibility signature and the publisher's own (DonTech ApS).
- **From:** `libusb-win32-bin-1.4.0.2.zip`, `bin/amd64/libusb0.sys`, of the project's release
  <https://github.com/mcuee/libusb-win32/releases/tag/release_1.4.0.2>.
  The zip's SHA-256 is `00004c92cdb99be36e17fb2377165eb97e63b48ba895bfc04a642ea9c3e26d94`.
- **SHA-256 of `libusb0.sys`:** `CDA0070FE4F7C5DE5D3BB06FA6D7E29E6F6740C0F2FA319FB5C1AF235D78D616`.
  `manager/build.ps1` checks it, and the elevated helper (`Weims.Usb/Driver/DriverSession.cs`) checks it
  again before it copies the file into `System32\drivers`.
- **Source:** the same release's source, tag `release_1.4.0.2` of
  <https://github.com/mcuee/libusb-win32>, which holds the driver's sources.
- **License:** the driver's source files are under the GNU General Public License, version 2 or (at your
  option) any later version; the release ships the text of version 3, which is `COPYING_GPL.txt` here.
  Weims itself is GPL-2.0-or-later.
