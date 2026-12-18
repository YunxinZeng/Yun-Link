// SPDX-License-Identifier: Apache-2.0
// LinkDesk's optional phone artwork, layered over scrcpy's existing video texture.
#ifndef LINKDESK_PHONE_FRAME_H
#define LINKDESK_PHONE_FRAME_H
#include "screen.h"
#include <SDL3/SDL.h>

void ld_frame_init(struct sc_screen *screen);
void ld_frame_destroy(struct sc_screen *screen);
bool ld_frame_enabled(void);
struct sc_size ld_outer_size(struct sc_size video);
void ld_frame_layout(struct sc_screen *screen, struct sc_size window);
void ld_frame_paint(struct sc_screen *screen);
bool ld_frame_control(struct sc_screen *screen, const SDL_Event *event);
bool ld_frame_tick(struct sc_screen *screen, const SDL_Event *event);
void ld_frame_clamp(struct sc_screen *screen, int32_t *x, int32_t *y);
#endif
