// SPDX-License-Identifier: GPL-2.0-or-later
#pragma once

#include <stdbool.h>

typedef struct {
    double x, y, width, height;
} Bounds;

// Use the system's close button as a size and position reference in points.
// The top and sides are resize handles. A proxy icon is a control, not a title.
static inline bool in_title_bar(Bounds w, Bounds close, double x, double y)
{
    double center = close.y + close.height / 2;
    return close.width >= 8 && close.width <= 24 && close.height >= 8 && close.height <= 24 &&
           center > w.y + 6 && center <= w.y + 36 &&
           x > w.x + 8 && x < w.x + w.width - 8 &&
           y > w.y + 6 && y < w.y + w.height - 8 &&
           y > center - 11 && y < center + 11;
}

static inline bool moved_together(Bounds start, Bounds now, double dx, double dy)
{
    if (start.width != now.width || start.height != now.height)
        return false;
    double x = now.x - start.x, y = now.y - start.y;
    return x*x + y*y >= 1 && x*dx + y*dy > 0 &&
           x*x + y*y <= dx*dx + dy*dy + 9;
}
