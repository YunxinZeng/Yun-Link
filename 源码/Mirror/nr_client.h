// LinkDesk adaptation for scrcpy 5.0.1 (Apache-2.0).
// SDL continues to own presentation, geometry, mouse transforms, focus and shortcuts.
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
typedef int (__cdecl *nr_process)(int,int,const unsigned char*,int,const unsigned char*,int,
                                  const unsigned char*,int,int,int,unsigned char*,int);
static HMODULE nr_lib;
static nr_process nr_run;
static unsigned char *nr_pixels;
static size_t nr_capacity;
static bool nr_failed;
static unsigned nr_frames;
static void linkdesk_nr_close(void) {
    if (nr_lib) {
        void (__cdecl *release)(void)=(void*)GetProcAddress(nr_lib,"DeskNrStop");
        printf("LinkDesk NR closing, frames=%u\n",nr_frames);
        if (release) release();
        printf("LinkDesk NR resources retired\n");
        // This is a one-window process. Keep the adapter mapped until SDL and
        // every driver callback have left the render thread at process exit.
    }
    nr_lib=NULL; nr_run=NULL;
    free(nr_pixels); nr_pixels=NULL; nr_capacity=0;
}
static void nr_title(SDL_Renderer *renderer,const char *suffix) {
    SDL_Window *window=SDL_GetRenderWindow(renderer);
    if (!window) return;
    static char title[512];
    if (!title[0]) SDL_strlcpy(title,SDL_GetWindowTitle(window),sizeof title);
    char display[640];
    SDL_snprintf(display,sizeof display,"%s   |   %s",title,suffix);
    SDL_SetWindowTitle(window,display);
}
static bool linkdesk_nr_import(struct sc_interop *interop,SDL_Renderer *renderer,const AVFrame *f) {
    if (nr_failed||!getenv("LINKDESK_NR")) return false;
    int w=f->width,h=f->height;
    size_t bytes=(size_t)w*h*4;
    int status=-1;
    if (!nr_lib) {
        nr_lib=LoadLibraryExW(L"LinkDesk.NR.dll",NULL,
                LOAD_LIBRARY_SEARCH_APPLICATION_DIR|LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (nr_lib) nr_run=(nr_process)(void*)GetProcAddress(nr_lib,"DeskNrFrame");
    }
    if (!nr_run||w<=0||h<=0||w>8192||h>8192||f->format!=AV_PIX_FMT_YUV420P) goto failed;
    if (bytes>nr_capacity) {
        unsigned char *pixels=realloc(nr_pixels,bytes);
        if(!pixels)goto failed;
        nr_capacity=bytes; nr_pixels=pixels;
    }
    status=nr_run(w,h,f->data[0],f->linesize[0],f->data[1],f->linesize[1],
                  f->data[2],f->linesize[2],f->colorspace==AVCOL_SPC_BT709,
                  f->color_range==AVCOL_RANGE_JPEG,nr_pixels,w*4);
    if(status!=1)goto failed;
    if (!interop->texture||interop->frame_size.width!=w||interop->frame_size.height!=h) {
        SDL_Texture *t=SDL_CreateTexture(renderer,SDL_PIXELFORMAT_RGBA32,SDL_TEXTUREACCESS_STREAMING,w,h);
        if(!t)goto failed;
        if(interop->texture)SDL_DestroyTexture(interop->texture);
        interop->texture=t;
        interop->frame_size=(struct sc_size){w,h};
    }
    if (!SDL_UpdateTexture(interop->texture,NULL,nr_pixels,w*4)) goto failed;
    if (++nr_frames==1||nr_frames%60==0) {
        char detail[128];
        SDL_snprintf(detail,sizeof detail,"DLSS 5 · NR  %dx%d  ·  %u 帧",w,h,nr_frames);
        nr_title(renderer,detail);
        printf("LinkDesk NR presented to SDL %dx%d count=%u\n",w,h,nr_frames);
    }
    return true;
failed:
    nr_failed=true;
    if(interop->texture){SDL_DestroyTexture(interop->texture);interop->texture=NULL;}
    char warning[120];
    SDL_snprintf(warning,sizeof warning,"DLSS-NR 不可用 (%d) · 原画",status);
    nr_title(renderer,warning);
    fprintf(stderr,"LinkDesk NR unavailable: %d\n",status);
    linkdesk_nr_close();
    return false;
}
