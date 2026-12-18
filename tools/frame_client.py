"""Apply the LinkDesk frame adapter to the verified scrcpy 5.0.1 source tree."""
import shutil
from build_mirror import MOD,patch

def attach(app,sources):
    target=app/'src/screen.c'
    for name in ['phone_frame.c','phone_frame.h']:
        shutil.copyfile(MOD/name,app/'src'/name)
    sources.append('src/phone_frame.c')
    patch(app/'src/events.h','    SC_EVENT_DISCONNECTED_TIMEOUT,',
          '    SC_EVENT_DISCONNECTED_TIMEOUT,\n    SC_EVENT_LINKDESK_FRAME,')
    patch(target,'#include "screen.h"','#include "screen.h"\n#include "phone_frame.h"')
    patch(target,'    sc_input_manager_init(&screen->im, &im_params);',
          '    sc_input_manager_init(&screen->im, &im_params);\n    ld_frame_init(screen);')
    patch(target,'sc_screen_destroy(struct sc_screen *screen) {',
          'sc_screen_destroy(struct sc_screen *screen) {\n    ld_frame_destroy(screen);')
    # The codec dimensions are not the outer window dimensions. Only window sizing
    # uses artwork geometry. Keep the original frame dimensions for the controller.
    patch(target,'get_initial_optimal_size(screen->content_size, screen->req.width,',
          'get_initial_optimal_size(ld_outer_size(screen->content_size), screen->req.width,')
    patch(target,'    set_aspect_ratio(screen, screen->content_size);\n    sc_sdl_set_window_size(screen->window, window_size);',
          '    set_aspect_ratio(screen, ld_outer_size(screen->content_size));\n    sc_sdl_set_window_size(screen->window, window_size);')
    patch(target,'    struct sc_size target_size = new_content_size;',
          '''    old_content_size = ld_outer_size(old_content_size);
    new_content_size = ld_outer_size(new_content_size);
    struct sc_size target_size = new_content_size;''')
    patch(target,'    struct sc_size optimal_size =\n        get_optimal_size(window_size, screen->content_size, false);',
          '''    struct sc_size optimal_size =
        get_optimal_size(window_size, ld_outer_size(screen->content_size), false);''')
    patch(target,'    set_aspect_ratio(screen, screen->content_size);\n    sc_sdl_set_window_size(screen->window, optimal_size);',
          '    set_aspect_ratio(screen, ld_outer_size(screen->content_size));\n    sc_sdl_set_window_size(screen->window, optimal_size);')
    patch(target,'\n    struct sc_size content_size = screen->content_size;\n    set_aspect_ratio(screen, content_size);',
          '\n    struct sc_size content_size = ld_outer_size(screen->content_size);\n    set_aspect_ratio(screen, content_size);')
    patch(target,'                         &screen->rect);','                         &screen->rect);\n    ld_frame_layout(screen,window_size);')
    patch(target,'end:\n    sc_sdl_render_present(renderer);','end:\n    ld_frame_paint(screen);\n    sc_sdl_render_present(renderer);')
    patch(target,'        case SC_EVENT_OPEN_WINDOW: {','''        case SC_EVENT_LINKDESK_FRAME:
            if (ld_frame_tick(screen,event)) sc_screen_render(screen,true);
            return;
        case SC_EVENT_OPEN_WINDOW: {''')
    patch(target,'    sc_input_manager_handle_event(&screen->im, event);\n}\n\nvoid\nsc_screen_handle_disconnection',
          '''    if (!ld_frame_control(screen,event)) {
        sc_input_manager_handle_event(&screen->im, event);
    }
}

void
sc_screen_handle_disconnection''')
    patch(target,'    x = (int64_t) (x - screen->rect.x) * w / screen->rect.w;',
          '    ld_frame_clamp(screen,&x,&y);\n    x = (int64_t) (x - screen->rect.x) * w / screen->rect.w;')
