// Development build only. This file is never part of LinkDesk.Mirror.exe.
// Test the SDL event path without controlling any other desktop window.
#include <stdio.h>
#include <stdlib.h>
#include <windows.h>
void ld_test_gestures(struct sc_screen *s);
static void ld_test_readback(struct sc_screen *s) {
    static int last=0,previous_click=0;
    const char *dir=getenv("LINKDESK_FRAME_TEST_DIR");
    if (!dir||!s->frame_size.width||!sc_texture_get(&s->tex))return;
    if (strncmp(SDL_GetWindowTitle(s->window),"LinkDesk-Frame-Check",20))return;
    char path[512];
    snprintf(path,sizeof path,"%s/frame-click",dir);
    FILE *click=fopen(path,"rt");
    if(click){
        int seq,x,y;
        if(fscanf(click,"%d %d %d",&seq,&x,&y)==3&&seq!=previous_click&&seq>0){
            previous_click=seq;
            SDL_Event e={0};
            e.button.type=SDL_EVENT_MOUSE_BUTTON_DOWN;
            e.button.windowID=SDL_GetWindowID(s->window);
            e.button.x=x;e.button.y=y;e.button.button=SDL_BUTTON_LEFT;
            e.button.clicks=1;e.button.down=true;
            SDL_PushEvent(&e);
            e.button.type=SDL_EVENT_MOUSE_BUTTON_UP;e.button.down=false;
            SDL_PushEvent(&e);
        }
        fclose(click);
    }
    snprintf(path,sizeof path,"%s/frame-request",dir);
    FILE *request=fopen(path,"rt");
    if(!request)return;
    int n=0;
    int got=fscanf(request,"%d",&n);
    fclose(request);
    if(got!=1||n<1||n>999||n==last)return;
    SDL_Surface *pixels=SDL_RenderReadPixels(s->renderer,NULL);
    if(!pixels)return;
    SDL_Surface *view=SDL_ConvertSurface(pixels,SDL_PIXELFORMAT_RGBA32);
    SDL_DestroySurface(pixels);
    if(!view)return;
    // The framebuffer also contains an invisible rectangle outside the native
    // shaped HWND. Export the compositor-visible region, with alpha elsewhere.
    HWND window=SDL_GetPointerProperty(SDL_GetWindowProperties(s->window),SDL_PROP_WINDOW_WIN32_HWND_POINTER,NULL);
    HRGN region=CreateRectRgn(0,0,0,0);
    if(window&&region&&GetWindowRgn(window,region)==COMPLEXREGION){
        for(int y=0;y<view->h;y++){
            Uint8 *dst=(Uint8*)view->pixels+y*view->pitch;
            for(int x=0;x<view->w;x++)dst[4*x+3]=PtInRegion(region,x,y)?255:0;
        }
    }
    if(region)DeleteObject(region);
    snprintf(path,sizeof path,"%s/render-%d.png",dir,n);
    if(SDL_SavePNG(view,path)){
        int width=0,height=0;
        SDL_GetWindowSize(s->window,&width,&height);
        snprintf(path,sizeof path,"%s/view-%d.txt",dir,n);
        FILE *fp=fopen(path,"wt");
        if(fp){
            fprintf(fp,"%d %d %d %d %.1f %.1f %.1f %.1f %d %d\n",width,height,s->content_size.width,s->content_size.height,s->rect.x,s->rect.y,s->rect.w,s->rect.h,view->w,view->h);
            fclose(fp);last=n;
        }
    }
    SDL_DestroySurface(view);
}

// Executed at a test tick, before the renderer is entered. Never manipulate
// desktop modifier state or dispatch a wheel to a different application.
static void ld_test_resize(struct sc_screen *s){
    static int last=0;
    const char *dir=getenv("LINKDESK_FRAME_TEST_DIR");
    if(!dir||!s->window_shown||!ld_frame_enabled()||
        strncmp(SDL_GetWindowTitle(s->window),"LinkDesk-Frame-Check",20))return;
    char path[512];snprintf(path,sizeof path,"%s/zoom-request",dir);
    FILE *fp=fopen(path,"rt");
    if(!fp)return;
    int action=0;int fields=fscanf(fp,"%d",&action);fclose(fp);
    if(fields!=1||!action||action==last)return;
    last=action;
    SDL_Event event={0};event.wheel.type=SDL_EVENT_MOUSE_WHEEL;
    event.wheel.y=action>0?1.0f:-1.0f;event.wheel.windowID=SDL_GetWindowID(s->window);
    SDL_Keymod saved=SDL_GetModState();SDL_SetModState(SDL_KMOD_CTRL);
    Uint64 flags=SDL_GetWindowFlags(s->window);
    int w0,h0,w1,h1;
    SDL_GetWindowSize(s->window,&w0,&h0);
    ld_frame_control(s,&event);
    SDL_SetModState(saved);
    SDL_GetWindowSize(s->window,&w1,&h1);
    printf("Test resize %d %dx%d -> %dx%d flags=%llu\n",action,w0,h0,w1,h1,(unsigned long long)flags);
}
