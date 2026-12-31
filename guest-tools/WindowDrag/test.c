// SPDX-License-Identifier: GPL-2.0-or-later
#include <assert.h>
#include "TitleBar.h"

int main(void)
{
    Bounds finder = {40, 48, 890, 380};
    Bounds close = {60, 64, 12, 12};
    assert(in_title_bar(finder, close, 416, 71));
    assert(!in_title_bar(finder, close, 524, 202)); // files
    assert(!in_title_bar(finder, close, 40, 71));   // left resize
    assert(!in_title_bar(finder, close, 929, 71));  // right resize
    assert(!in_title_bar(finder, close, 416, 51));  // top resize
    assert(!in_title_bar(finder, close, 416, 422)); // bottom resize
    assert(!in_title_bar(finder, (Bounds){0}, 416, 71));
    assert(!in_title_bar(finder, (Bounds){60, 114, 12, 12}, 416, 121));
    assert(!moved_together(finder, finder, 40, 0)); // no movement
    assert(!moved_together(finder, (Bounds){41, 48, 889, 380}, 3, 0));
    assert(!moved_together(finder, (Bounds){40, 50, 890, 378}, 0, 4));
    assert(!moved_together(finder, (Bounds){38, 48, 890, 380}, 2, 0));
    assert(!moved_together(finder, (Bounds){81, 48, 890, 380}, 2, 0));
    assert(moved_together(finder, (Bounds){42, 48, 890, 380}, 4, 0));
    assert(moved_together(finder, (Bounds){40, 46, 890, 380}, 0, -3));
    return 0;
}
