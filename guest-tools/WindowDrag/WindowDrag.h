// SPDX-License-Identifier: GPL-2.0-or-later
#pragma once
#include <stdbool.h>

// The application owns the main run loop. Only an explicit user action may prompt.
enum { WeimsDragOK = 0, WeimsDragNeedsAccess = 3, WeimsDragAXError = 4, WeimsDragTapError = 5 };
int WeimsDragStart(bool prompt);
bool WeimsDragRunning(void);
void WeimsDragStop(void);
