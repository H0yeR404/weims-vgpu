// SPDX-License-Identifier: GPL-2.0-or-later
namespace Weims.Usb;

/// <summary>
/// The USB passthrough helper of Weims Manager. Its commands come with the parts that need them: so far this
/// program holds the usbredir host (<see cref="Redir.RedirHost"/>) and the libusb0 backend
/// (<see cref="Devices.Libusb0Device"/>); Weims.Usb.Tests drives them (its forward command) until Manager does.
/// </summary>
static class Program
{
    static int Main() => 2;
}
