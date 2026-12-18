// SPDX-License-Identifier: Apache-2.0
// LinkDesk additions for scrcpy 5.0.1 on Windows. One SDL window and one
// renderer per process. No second video stream or independent input protocol.
#include "phone_frame.h"
#include <windows.h>
#include <commctrl.h>
#include <stdio.h>
#include <math.h>
#include <stdlib.h>
#include "util/sdl.h"
#include "util/log.h"
#include "options.h"

struct ld_art {
    int width, height, left, top, sw, sh;
    int safe_left, safe_right, safe_top, safe_bottom;
    bool safe, fit_screen;
    SDL_Texture *texture;
    SDL_Surface *mask;
    int *start, *end; // opaque horizontal span for each scan line, in portrait
};

struct ld_layout {
    // Portrait artwork is sliced into three strips. Only the straight
    // mid-section changes length. The corners and camera keep their scale.
    float cap_top, cap_bottom, height;
    SDL_FRect outer;
    int turn;
    int window_w, window_h;
    float density;
};

static struct {
    wchar_t file[32768];
    FILETIME seen;
    bool exists;
    bool was_borderless;
    SDL_TimerID timer;
    struct ld_art art;
    struct ld_layout layout;
    bool changing, region_dirty, in_size_move, subclassed;
    int preferred_edge;
    Uint32 mouse;
    SDL_FPoint mouse_position;
    // Right-drag moves the window, a stationary right-click retains scrcpy's
    // Back action. Alt + left also works in the ordinary titled window.
    SDL_MouseButtonEvent drag_press;
    SDL_FPoint drag_pointer;
    int drag_x,drag_y;
    bool moved, back, captured;
    SDL_TouchFingerEvent fingers[32];
    unsigned contacts;
} phone;

bool ld_frame_enabled(void) {
    return phone.art.texture != NULL;
}

static HWND native_window(SDL_Window *window) {
    return SDL_GetPointerProperty(SDL_GetWindowProperties(window),
                                  SDL_PROP_WINDOW_WIN32_HWND_POINTER, NULL);
}

static void free_art(struct ld_art *a) {
    if (a->texture) SDL_DestroyTexture(a->texture);
    if (a->mask) SDL_DestroySurface(a->mask);
    SDL_free(a->start);
    SDL_free(a->end);
    *a = (struct ld_art){0};
}

static SDL_Surface *image(const char *id, bool mask) {
    const char *base=SDL_GetBasePath();
    if (!base) return NULL;
    char *file=NULL;
    if (SDL_asprintf(&file,"%s../Apple/Frames/%s%s.png",base,id,mask?"-screen":"")<0) return NULL;
    SDL_Surface *source=SDL_LoadPNG(file);
    SDL_free(file);
    if (!source) return NULL;
    SDL_Surface *out=SDL_ConvertSurface(source,SDL_PIXELFORMAT_RGBA32);
    SDL_DestroySurface(source);
    return out;
}

static Uint8 *row(SDL_Surface *s,int y) {
    return (Uint8*)s->pixels+y*s->pitch;
}

static bool unobstructed(struct ld_art *a, int y) {
    Uint8 *coverage=row(a->mask,y);
    for(int x=a->left+a->safe_left; x<a->left+a->sw-a->safe_right; ++x) {
        if(coverage[4*x]<248) return false;
    }
    return true;
}

static void find_clear_bounds(struct ld_art *a) {
    // Inscribe a rectangle under the physical sensor and above the lower
    // corners. Inspect the mask itself so classic and notched phones work too.
    int cy=a->top+a->sh/2;
    Uint8 *m=row(a->mask,cy);
    int lo=a->left,hi=a->left+a->sw;
    while(lo<hi && m[4*lo]<248) ++lo;
    while(hi>lo && m[4*(hi-1)]<248) --hi;
    a->safe_left=lo-a->left+2;
    a->safe_right=a->left+a->sw-hi+2;
    int top=a->top,bottom=a->top+a->sh;
    // The Dynamic Island can be separated from the upper edge by clear glass.
    for(int i=0;i<a->sh/3;i++){
        int u=a->top+i, v=a->top+a->sh-1-i;
        if(!unobstructed(a,u)) top=u+1;
        if(!unobstructed(a,v)) bottom=v;
    }
    a->safe_top=top-a->top+2;
    a->safe_bottom=a->top+a->sh-bottom+2;
}

static bool load_art(SDL_Renderer *renderer, const char *id, struct ld_art *a) {
    if (strncmp(id,"iphone",6)!=0 || (id[6] && id[6]!='-')) return false;
    for(const char *p=id;*p;p++)
        if(!((*p>='a'&&*p<='z')||(*p>='0'&&*p<='9')||*p=='-'||*p=='_'))return false;
    if (a->width<100||a->height<100||a->width>4096||a->height>4096||
        a->left<0||a->top<0||a->sw<80||a->sh<80||
        a->sw>a->width||a->sh>a->height||
        a->left>a->width-a->sw||a->top>a->height-a->sh)return false;
    SDL_Surface *src=image(id,false);
    a->mask=image(id,true);
    if(!src||!a->mask||src->w!=a->width||src->h!=a->height||
       a->mask->w!=a->width||a->mask->h!=a->height) goto fail;
    a->start=SDL_malloc(a->height*sizeof(int));a->end=SDL_malloc(a->height*sizeof(int));
    if(!a->start||!a->end)goto fail;
    for(int y=0;y<a->height;y++) {
        Uint8 *pixels=row(src,y),*mask=row(a->mask,y);
        int first=a->width,last=-1;
        for(int x=0;x<a->width;x++){
            int i=x*4;
            int alpha=pixels[i+3],clear=mask[i];
            if(alpha+clear>=90){if(first==a->width)first=x; last=x;}
            if(x>=a->left&&x<a->left+a->sw&&y>=a->top&&y<a->top+a->sh&&alpha+clear<255){
                // Fill only gaps between camera/metal and the screen mask.
                int opacity=255-clear;
                for(int k=0;k<3;k++)pixels[i+k]=(Uint8)(pixels[i+k]*alpha/opacity);
                pixels[i+3]=(Uint8)opacity;
            }
        }
        a->start[y]=first; a->end[y]=last+1;
    }
    find_clear_bounds(a);
    if(a->safe_left+a->safe_right>=a->sw/2)goto fail;
    a->texture=SDL_CreateTextureFromSurface(renderer,src);
    if(!a->texture)goto fail;
    SDL_SetTextureBlendMode(a->texture,SDL_BLENDMODE_BLEND);
    SDL_SetTextureScaleMode(a->texture,SDL_SCALEMODE_LINEAR);
    SDL_DestroySurface(src);
    return true;
fail:
    if(src)SDL_DestroySurface(src);
    return false;
}

// A per-device preference is replaced atomically by WPF. Never accept paths
// from this document. Only the local catalog filename stem and bounds are used.
static bool reload(struct sc_screen *s) {
    WIN32_FILE_ATTRIBUTE_DATA attrs={0};
    bool found=GetFileAttributesExW(phone.file,GetFileExInfoStandard,&attrs)!=0;
    if(found==phone.exists&&(!found||CompareFileTime(&attrs.ftLastWriteTime,&phone.seen)==0))return false;
    if(!found&&GetLastError()!=ERROR_FILE_NOT_FOUND&&GetLastError()!=ERROR_PATH_NOT_FOUND)return false;
    struct ld_art next={0};
    int enabled=0, safe=0, fit=0;
    char id[100]={0},line[256]={0};
    if(found){
        FILE *f=_wfopen(phone.file,L"rb");
        if(!f)return false;
        bool got=fgets(line,sizeof line,f)!=NULL;
        fclose(f);
        if(!got)return false;
        bool legacy=!strncmp(line,"LD1 ",4);
        int fields=legacy?sscanf(line,"LD1 %1d %1d %4d %4d %4d %4d %4d %4d %99s",
            &enabled,&safe,&next.width,&next.height,&next.left,&next.top,&next.sw,&next.sh,id):
            sscanf(line,"LD2 %1d %1d %1d %4d %4d %4d %4d %4d %4d %99s",
            &enabled,&safe,&fit,&next.width,&next.height,&next.left,&next.top,&next.sw,&next.sh,id);
        phone.seen=attrs.ftLastWriteTime;phone.exists=true;
        if(fields!=(legacy?9:10)||enabled<0||enabled>1||safe<0||safe>1||fit<0||fit>1){
            LOGW("LinkDesk: invalid frame preference");
            return false;
        }
        next.safe=safe!=0;
        next.fit_screen=fit!=0;
        if(enabled&&!load_art(s->renderer,id,&next)){
            LOGW("LinkDesk: device artwork unavailable: %s",SDL_GetError());
            free_art(&next);return false;
        }
    }
    phone.exists=found;
    bool was=ld_frame_enabled();
    free_art(&phone.art);phone.art=next;
    phone.region_dirty=true;
    LOGI("LinkDesk frame %s; fit=%s; preserve_edges=%d",enabled?id:"off",fit?"screen":"body",safe);
    return was||enabled;
}

static struct ld_layout geometry(struct sc_size video, int turn) {
    const struct ld_art *a=&phone.art;
    int vw=MIN(video.width,video.height),vh=MAX(video.width,video.height);
    float live_width=a->sw-(a->safe?a->safe_left+a->safe_right:0);
    float live_height=live_width*vh/MAX(1,vw);
    // Default: keep the selected iPhone body intact. Fit Android into its
    // display opening without removing any rows or columns before masking.
    // Optional: preserve the decoded aspect and only extend the side rails.
    float shell_h=a->fit_screen?a->height-a->sh+live_height+
                    (a->safe?a->safe_top+a->safe_bottom:0):(float)a->height;
    float cap=MIN(a->height*.23f,MIN(shell_h*.32f,a->sw*.40f));
    return (struct ld_layout){.height=shell_h,.cap_top=cap,.cap_bottom=cap,.turn=turn};
}
struct sc_size ld_outer_size(struct sc_size video) {
    if(!ld_frame_enabled()||!video.width||!video.height)return video;
    struct ld_layout g=geometry(video,0);
    float unit=(float)MIN(video.width,video.height)/(phone.art.sw-(phone.art.safe?phone.art.safe_left+phone.art.safe_right:0));
    unsigned w=(unsigned)lroundf(phone.art.width*unit);
    unsigned h=(unsigned)lroundf(g.height*unit);
    if(!w||!h||w>65535||h>65535)return video;
    return video.width>video.height?(struct sc_size){h,w}:(struct sc_size){w,h};
}

static float source_y(float y) {
    const struct ld_layout *g=&phone.layout;
    if(y<=g->cap_top)return y;
    if(y>=g->height-g->cap_bottom)return y+phone.art.height-g->height;
    return g->cap_top+(y-g->cap_top)*(phone.art.height-g->cap_top-g->cap_bottom)/
            (g->height-g->cap_top-g->cap_bottom);
}

static SDL_FRect to_window(float x,float y,float w,float h) {
    const struct ld_layout *g=&phone.layout;
    float k=(g->turn&1?g->outer.h:g->outer.w)/phone.art.width;
    float left=x,top=y;
    if(g->turn==1){left=g->height-y-h;top=x;}
    if(g->turn==2){left=phone.art.width-x-w;top=g->height-y-h;}
    if(g->turn==3){left=y;top=phone.art.width-x-w;}
    if(g->turn&1){float temp=w;w=h;h=temp;}
    return (SDL_FRect){g->outer.x+k*left,g->outer.y+k*top,w*k,h*k};
}

static bool hit_video(struct sc_screen *s,float x,float y) {
    if(!ld_frame_enabled())return true;
    const SDL_FRect *r=&s->rect;
    if(x<r->x||y<r->y||x>=r->x+r->w||y>=r->y+r->h)return false;
    const struct ld_layout *g=&phone.layout;
    float u=(x-g->outer.x)/MAX(1,g->outer.w),v=(y-g->outer.y)/MAX(1,g->outer.h);
    for(int i=0;i<g->turn;i++){float prev=u;u=v;v=1.f-prev;}
    int px=(int)(u*phone.art.width),py=(int)source_y(v*g->height);
    return px>=0&&py>=0&&px<phone.art.width&&py<phone.art.height&&row(phone.art.mask,py)[px*4]>127;
}

#include "events.h"

static void shape_window(struct sc_screen *s) {
    // Windows GDI regions work for both D3D11VA and the NR upload path.
    // Build once per geometry change, never sample the captured video.
    struct ld_layout *g=&phone.layout;
    HWND hwnd=native_window(s->window);
    if(!hwnd||!ld_frame_enabled()||g->outer.w<1||g->outer.h<1)return;
    int n=(int)lroundf((g->turn&1?g->outer.w:g->outer.h)*g->density);
    if(n<=0||n>32768)return;
    HRGN region=CreateRectRgn(0,0,0,0);
    HRGN part=CreateRectRgn(0,0,0,0);
    if(!region||!part)goto done;
    int last_a=-1,last_b=-1,first=0;
    for(int i=0;i<=n;i++){
        int x1=0,x2=0;
        if(i<n){
            float v=(i+.5f)/n;
            if(g->turn==1||g->turn==2)v=1.f-v;
            int py=CLAMP((int)source_y(v*g->height),0,phone.art.height-1);
            if(phone.art.end[py]>phone.art.start[py]){
                int lo=phone.art.start[py],hi=phone.art.end[py];
                if(g->turn==2||g->turn==3){
                    int temp=lo;lo=phone.art.width-hi;hi=phone.art.width-temp;
                }
                float cross=g->turn&1?g->outer.h:g->outer.w;
                float origin=g->turn&1?g->outer.y:g->outer.x;
                x1=(int)lroundf((origin+cross*lo/phone.art.width)*g->density);
                x2=(int)lroundf((origin+cross*hi/phone.art.width)*g->density);
            }
        }
        if(x1==last_a&&x2==last_b)continue;
        if(last_b>last_a){
            int start=(int)lroundf((g->turn&1?g->outer.x:g->outer.y)*g->density);
            if(g->turn&1)SetRectRgn(part,start+first,last_a,start+i,last_b);
            else SetRectRgn(part,last_a,start+first,last_b,start+i);
            CombineRgn(region,region,part,RGN_OR);
        }
        first=i;last_a=x1;last_b=x2;
    }
    RECT bounds;
    if(GetRgnBox(region,&bounds)>NULLREGION&&SetWindowRgn(hwnd,region,TRUE))region=NULL;
done:
    if(region)DeleteObject(region);
    if(part)DeleteObject(part);
}

void ld_frame_layout(struct sc_screen *s,struct sc_size window) {
    if(!ld_frame_enabled()||s->is_icon_active||!window.width||!window.height
       ||!s->content_size.width||!s->content_size.height)return;
    // Physical Android landscape has its sensor on the left. Apply any additional
    // local scrcpy rotation independently of the encoder's current orientation.
    int turn=((s->frame_size.width>s->frame_size.height?3:0)+
              sc_orientation_get_rotation(s->orientation))&3;
    if((turn&1)!=(s->content_size.width>s->content_size.height))turn=s->content_size.width>s->content_size.height?3:0;
    struct ld_layout g=geometry(s->content_size,turn);
    const struct ld_art *a=&phone.art;
    float raw_w=turn&1?g.height:a->width;
    float raw_h=turn&1?a->width:g.height;
    float scale=MIN(window.width/raw_w,window.height/raw_h);
    g.outer=(SDL_FRect){(window.width-scale*raw_w)/2,(window.height-scale*raw_h)/2,scale*raw_w,scale*raw_h};
    g.window_w=window.width;g.window_h=window.height;
    g.density=SDL_GetWindowPixelDensity(s->window);
    if(g.density<=0)g.density=1.f;
    bool changed=phone.region_dirty||g.turn!=phone.layout.turn||g.window_w!=phone.layout.window_w
                 ||g.window_h!=phone.layout.window_h||g.height!=phone.layout.height||g.density!=phone.layout.density;
    phone.layout=g;
    int left=a->left+(a->safe?a->safe_left:0),top=a->top+(a->safe?a->safe_top:0);
    int width=a->sw-(a->safe?a->safe_left+a->safe_right:0);
    float height=g.height-(a->height-a->sh)-(a->safe?a->safe_top+a->safe_bottom:0);
    SDL_FRect viewport=to_window(left,top,width,height);
    if(a->safe&&!a->fit_screen){
        // Fit the full undistorted frame inside the fixed unobstructed area.
        float scale=MIN(viewport.w/s->content_size.width,viewport.h/s->content_size.height);
        float w=scale*s->content_size.width,h=scale*s->content_size.height;
        viewport.x+=(viewport.w-w)*.5f;viewport.y+=(viewport.h-h)*.5f;
        viewport.w=w;viewport.h=h;
    }
    // sc_screen_convert_window_to_frame_coords() is shared by the upstream
    // mouse, finger, wheel and Ctrl+drag paths. Feed it the real video bounds.
    float x=roundf(viewport.x),y=roundf(viewport.y);
    s->rect=(SDL_FRect){x,y,MAX(1.f,roundf(viewport.x+viewport.w)-x),
                           MAX(1.f,roundf(viewport.y+viewport.h)-y)};
    if(changed&&!phone.changing){
        phone.region_dirty=false;phone.changing=true;
        shape_window(s);
        phone.changing=false;
    }
}

static SDL_HitTestResult SDLCALL on_hit(SDL_Window *w,const SDL_Point *point,void *context) {
    struct sc_screen *s=context;
    if(!ld_frame_enabled()||!s->window_shown||phone.mouse||phone.contacts||phone.drag_press.button)return SDL_HITTEST_NORMAL;
    SDL_WindowFlags flags=SDL_GetWindowFlags(w);
    if(flags&SDL_WINDOW_FULLSCREEN)return SDL_HITTEST_NORMAL;
    if((GetKeyState(VK_MENU)&0x8000)&&!(GetKeyState(VK_CONTROL)&0x8000))return SDL_HITTEST_DRAGGABLE;
    if(hit_video(s,point->x,point->y))return SDL_HITTEST_NORMAL;
    // Only resize on the housing. The Android glass keeps its entire touch
    // area, including thin system bars and the home gesture at the bottom.
    const SDL_FRect *r=&phone.layout.outer;
    float x=point->x-r->x,y=point->y-r->y;
    float band=MIN(82.f,MIN(r->w,r->h)*.14f);
    if(!(flags&SDL_WINDOW_MAXIMIZED)&&x>=0&&y>=0&&x<r->w&&y<r->h){
        if(x<band&&y<band)return SDL_HITTEST_RESIZE_TOPLEFT;
        if(x>=r->w-band&&y<band)return SDL_HITTEST_RESIZE_TOPRIGHT;
        if(x<band&&y>=r->h-band)return SDL_HITTEST_RESIZE_BOTTOMLEFT;
        if(x>=r->w-band&&y>=r->h-band)return SDL_HITTEST_RESIZE_BOTTOMRIGHT;
    }
    return SDL_HITTEST_DRAGGABLE;
}

static Uint32 SDLCALL tick(void *data,SDL_TimerID id,Uint32 interval) {
    (void)data;(void)id;
    SDL_Event event={.type=SC_EVENT_LINKDESK_FRAME};
    SDL_PushEvent(&event);
    return interval;
}

// SDL's Win32 WM_SIZING handler subtracts a caption and resize borders
// derived from the HWND style. A shaped borderless window still has style
// bits for resizing but no visible non-client frame. Constrain the *actual*
// rectangle on this window only. Keep the opposite corner fixed at any DPI.
static bool constrain_corner(RECT *rect,WPARAM edge,SDL_FRect outer) {
    bool left=edge==WMSZ_TOPLEFT||edge==WMSZ_BOTTOMLEFT;
    bool right=edge==WMSZ_TOPRIGHT||edge==WMSZ_BOTTOMRIGHT;
    bool top=edge==WMSZ_TOPLEFT||edge==WMSZ_TOPRIGHT;
    if(!rect||(!left&&!right)||outer.w<=0||outer.h<=0)return false;
    double ratio=(double)outer.w/outer.h;
    // Project pointer motion onto the diagonal: either axis can resize.
    double h=((rect->right-rect->left)*ratio+(rect->bottom-rect->top))/(1.+ratio*ratio);
    h=MAX(h,MAX(140.,140./ratio));
    LONG width=lround(h*ratio),height=lround(h);
    if(left)rect->left=rect->right-width;else rect->right=rect->left+width;
    if(top)rect->top=rect->bottom-height;else rect->bottom=rect->top+height;
    return true;
}

static LRESULT CALLBACK sizing_proc(HWND hwnd,UINT msg,WPARAM wp,LPARAM lp,UINT_PTR key,DWORD_PTR ref) {
    struct sc_screen *s=(struct sc_screen*)ref;
    if(msg==WM_NCDESTROY){
        RemoveWindowSubclass(hwnd,sizing_proc,key);
        phone.subclassed=false;
    }else if((msg==WM_SYSKEYDOWN||msg==WM_KEYDOWN)&&wp==VK_F4&&
             ((lp&(1L<<29))||(GetKeyState(VK_MENU)&0x8000))){
        // Preserve Windows' Alt+F4 even if the SDL shortcut state lost Alt
        // during a native move/resize. Never send the close chord to Android.
        if(!(lp&(1L<<30)))PostMessageW(hwnd,WM_CLOSE,0,0);
        return 0;
    }else if(msg==WM_ENTERSIZEMOVE){
        phone.in_size_move=true;
    }else if(msg==WM_EXITSIZEMOVE){
        phone.in_size_move=false;
    }else if(msg==WM_SIZING&&ld_frame_enabled()&&s->window_shown&&!s->disconnected&&
            s->window_aspect_ratio_lock&&constrain_corner((RECT*)lp,wp,phone.layout.outer)){
        return TRUE;
    }
    return DefSubclassProc(hwnd,msg,wp,lp);
}

static void decorations(struct sc_screen *s) {
    bool active=ld_frame_enabled();
    if(!active){
        HWND hwnd=native_window(s->window);
        if(hwnd)SetWindowRgn(hwnd,NULL,TRUE);
    }
    SDL_SetWindowBordered(s->window,!active&&!phone.was_borderless);
    SDL_SetWindowHitTest(s->window,active?on_hit:NULL,active?s:NULL);
    SDL_SetWindowMinimumSize(s->window,active?140:1,active?140:1);
}

void ld_frame_init(struct sc_screen *s) {
    if(!s->video||s->camera||s->flex_display)return;
    DWORD n=GetEnvironmentVariableW(L"LINKDESK_FRAME_SETTINGS",phone.file,ARRAY_LEN(phone.file));
    if(!n||n>=ARRAY_LEN(phone.file))return;
    phone.was_borderless=(SDL_GetWindowFlags(s->window)&SDL_WINDOW_BORDERLESS)!=0;
    HWND hwnd=native_window(s->window);
    phone.subclassed=hwnd&&SetWindowSubclass(hwnd,sizing_proc,1,(DWORD_PTR)s);
    if(!phone.subclassed)LOGW("LinkDesk: using default resize constraints");
    if(reload(s))decorations(s);
    phone.timer=SDL_AddTimer(350,tick,NULL);
}

void ld_frame_destroy(struct sc_screen *s) {
    if(phone.subclassed){
        RemoveWindowSubclass(native_window(s->window),sizing_proc,1);
        phone.subclassed=false;
    }
    if(phone.captured)SDL_CaptureMouse(false);
    if(phone.timer)SDL_RemoveTimer(phone.timer);
    if(ld_frame_enabled())SDL_SetWindowHitTest(s->window,NULL,NULL);
    free_art(&phone.art);
}

static void resize_at_center(struct sc_screen *s,struct sc_size target) {
    struct sc_size current=sc_sdl_get_window_size(s->window);
    struct sc_point where=sc_sdl_get_window_position(s->window);
    SDL_Rect work={0};
    SDL_GetDisplayUsableBounds(SDL_GetDisplayForWindow(s->window),&work);
    int x=where.x+((int)current.width-target.width)/2,y=where.y+((int)current.height-target.height)/2;
    if(work.w>=target.width)x=CLAMP(x,work.x,work.x+work.w-target.width);
    if(work.h>=target.height)y=CLAMP(y,work.y,work.y+work.h-target.height);
    sc_sdl_set_window_size(s->window,target);
    SDL_SetWindowPosition(s->window,x,y);
}

bool ld_frame_tick(struct sc_screen *s,const SDL_Event *e) {
    if(e->type!=SC_EVENT_LINKDESK_FRAME)return false;
    if(phone.changing||phone.in_size_move||!s->window_shown||s->disconnected||phone.contacts||phone.mouse||phone.drag_press.button)return false;
    struct sc_size old=ld_outer_size(s->content_size);
    if(!reload(s))return false;
    phone.changing=true;
    struct sc_size now=ld_outer_size(s->content_size);
    struct sc_size window=sc_sdl_get_window_size(s->window);
    if(s->window_aspect_ratio_lock)SDL_SetWindowAspectRatio(s->window,0,0);
    decorations(s);
    if(s->window_aspect_ratio_lock&&now.height){
        float ratio=(float)now.width/now.height;
        SDL_SetWindowAspectRatio(s->window,ratio,ratio);
    }
    if((old.width!=now.width||old.height!=now.height)&&
       !(SDL_GetWindowFlags(s->window)&(SDL_WINDOW_FULLSCREEN|SDL_WINDOW_MAXIMIZED|SDL_WINDOW_MINIMIZED))){
        // Changing aspect ratio must not make the window progressively smaller.
        int edge=MAX(window.width,window.height);
        // SDL/Win32 can round a constrained resize by a pixel on each change.
        // Retain the user's last chosen extent across switches, not its rounded result.
        if(!phone.preferred_edge||abs(edge-phone.preferred_edge)>6)phone.preferred_edge=edge;
        float scale=(float)phone.preferred_edge/MAX(now.width,now.height);
        SDL_Rect bounds;
        if(SDL_GetDisplayUsableBounds(SDL_GetDisplayForWindow(s->window),&bounds)){
            scale=MIN(scale,MIN(bounds.w/(float)now.width,bounds.h/(float)now.height));
        }
        resize_at_center(s,(struct sc_size){MAX(1,lroundf(now.width*scale)),MAX(1,lroundf(now.height*scale))});
    }
    phone.changing=false;
    return true;
}

void ld_frame_clamp(struct sc_screen *s,int32_t *x,int32_t *y) {
    if(!ld_frame_enabled())return;
    *x=CLAMP(*x,(int)s->rect.x,(int)(s->rect.x+s->rect.w)-1);
    *y=CLAMP(*y,(int)s->rect.y,(int)(s->rect.y+s->rect.h)-1);
}

static void finish_drag(void) {
    if(!phone.drag_press.button)return;
    phone.drag_press.button=0;
    if(phone.captured)SDL_CaptureMouse(false);
    phone.captured=false;
}

static bool drag_window(struct sc_screen *s,const SDL_Event *e,SDL_FPoint cursor,SDL_Keymod mods) {
    if(e->type==SDL_EVENT_WINDOW_FOCUS_LOST||e->type==SDL_EVENT_WINDOW_MINIMIZED){
        finish_drag();
        return false;
    }
    if(phone.drag_press.button){
        bool released=e->type==SDL_EVENT_MOUSE_BUTTON_UP&&e->button.button==phone.drag_press.button;
        if(e->type==SDL_EVENT_MOUSE_MOTION||released){
            // A fast drag may end between consecutive SDL event polls. Check the
            // final displacement too, before deciding whether this was Back.
            int dx=lroundf(cursor.x-phone.drag_pointer.x),dy=lroundf(cursor.y-phone.drag_pointer.y);
            if(!phone.moved&&(abs(dx)>=GetSystemMetrics(SM_CXDRAG)||abs(dy)>=GetSystemMetrics(SM_CYDRAG)))phone.moved=true;
            if(phone.moved){
                int x,y;
                if(SDL_GetWindowPosition(s->window,&x,&y)&&(x!=phone.drag_x+dx||y!=phone.drag_y+dy))
                    SDL_SetWindowPosition(s->window,phone.drag_x+dx,phone.drag_y+dy);
            }
            if(!released)return true;
            bool click=phone.back&&!phone.moved;
            SDL_Event down={0};down.button=phone.drag_press;
            finish_drag();
            if(click){
                // Forward the usual back button only once an unmoved click is
                // confirmed. Moving the desktop window never navigates Android.
                sc_input_manager_handle_event(&s->im,&down);
                sc_input_manager_handle_event(&s->im,e);
            }
            return true;
        }
        return e->type==SDL_EVENT_MOUSE_BUTTON_DOWN||e->type==SDL_EVENT_MOUSE_BUTTON_UP||
               e->type==SDL_EVENT_MOUSE_WHEEL||e->type==SDL_EVENT_FINGER_DOWN||
               e->type==SDL_EVENT_FINGER_MOTION||e->type==SDL_EVENT_FINGER_UP;
    }
    if(e->type!=SDL_EVENT_MOUSE_BUTTON_DOWN||e->button.which==SDL_TOUCH_MOUSEID||
       phone.mouse||phone.contacts||s->im.mouse_buttons_state||
       (SDL_GetWindowFlags(s->window)&(SDL_WINDOW_FULLSCREEN|SDL_WINDOW_MAXIMIZED|SDL_WINDOW_MINIMIZED)))return false;
    bool alt=e->button.button==SDL_BUTTON_LEFT&&(mods&SDL_KMOD_ALT)&&!(mods&SDL_KMOD_CTRL);
    bool right=e->button.button==SDL_BUTTON_RIGHT&&!(mods&(SDL_KMOD_ALT|SDL_KMOD_CTRL|SDL_KMOD_SHIFT|SDL_KMOD_GUI))
        &&s->im.mouse_bindings.pri.right_click==SC_MOUSE_BINDING_BACK;
    if(!alt&&!right)return false;
    if(!SDL_GetWindowPosition(s->window,&phone.drag_x,&phone.drag_y))return false;
    phone.drag_press=e->button;phone.moved=false;
    phone.back=right&&hit_video(s,e->button.x,e->button.y);
    phone.drag_pointer=cursor;
    phone.captured=SDL_GetMouseFocus()==s->window&&SDL_CaptureMouse(true);
    return true;
}

bool ld_frame_control(struct sc_screen *s,const SDL_Event *e) {
    if(!phone.file[0]||s->disconnected)return false;
    if(!s->im.mp||!s->im.mp->relative_mode){
        SDL_FPoint pointer={0};
        if(phone.drag_press.button||e->type==SDL_EVENT_MOUSE_BUTTON_DOWN)
            SDL_GetGlobalMouseState(&pointer.x,&pointer.y);
        if(drag_window(s,e,pointer,SDL_GetModState()))return true;
    }
    if(!ld_frame_enabled())return false;
    if(e->type==SDL_EVENT_WINDOW_FOCUS_LOST){
        // Focus loss can precede the OS mouse-up. Finish accepted gestures before
        // switching profiles. Never turn a bezel click into a display press.
        for(int i=1;i<=5;i++)if(phone.mouse&SDL_BUTTON_MASK(i)){
            SDL_Event up={0};
            up.button.type=SDL_EVENT_MOUSE_BUTTON_UP;
            up.button.button=(Uint8)i;
            up.button.x=phone.mouse_position.x;
            up.button.y=phone.mouse_position.y;
            sc_input_manager_handle_event(&s->im,&up);
        }
        phone.mouse=0;
        while(phone.contacts){
            SDL_Event up={0};
            up.tfinger=phone.fingers[--phone.contacts];
            up.tfinger.type=SDL_EVENT_FINGER_UP;up.tfinger.pressure=0;
            sc_input_manager_handle_event(&s->im,&up);
        }
        return false;
    }
    if(e->type==SDL_EVENT_MOUSE_WHEEL&&(SDL_GetModState()&SDL_KMOD_CTRL)){
        if(SDL_GetWindowFlags(s->window)&(SDL_WINDOW_FULLSCREEN|SDL_WINDOW_MAXIMIZED|SDL_WINDOW_MINIMIZED))return true;
        struct sc_size size=sc_sdl_get_window_size(s->window);
        struct sc_size outer=ld_outer_size(s->content_size);
        SDL_Rect work;
        if(!SDL_GetDisplayUsableBounds(SDL_GetDisplayForWindow(s->window),&work)||!outer.width||!outer.height)return true;
        float factor=MIN(size.width/(float)outer.width,size.height/(float)outer.height)*(e->wheel.y>0?1.1f:1/1.1f);
        factor=MIN(MAX(factor,175.f/MIN(outer.width,outer.height)),MIN(work.w/(float)outer.width,work.h/(float)outer.height));
        phone.preferred_edge=lroundf(factor*MAX(outer.width,outer.height));
        resize_at_center(s,(struct sc_size){lroundf(factor*outer.width),lroundf(factor*outer.height)});
        return true;
    }
    if(s->im.mp&&s->im.mp->relative_mode)return false;
    if(e->type==SDL_EVENT_MOUSE_BUTTON_DOWN||e->type==SDL_EVENT_MOUSE_BUTTON_UP){
        if(e->button.which==SDL_TOUCH_MOUSEID||!e->button.button||e->button.button>31)return true;
        Uint32 bit=SDL_BUTTON_MASK(e->button.button);
        if(e->type==SDL_EVENT_MOUSE_BUTTON_DOWN){
            if(!hit_video(s,e->button.x,e->button.y))return true;
            phone.mouse_position=(SDL_FPoint){e->button.x,e->button.y};
            phone.mouse|=bit;
        }else{
            if(!(phone.mouse&bit))return true;
            phone.mouse&=~bit;
        }
    }else if(e->type==SDL_EVENT_MOUSE_MOTION){
        if(phone.mouse){phone.mouse_position=(SDL_FPoint){e->motion.x,e->motion.y};return false;}
        return !hit_video(s,e->motion.x,e->motion.y);
    }else if(e->type==SDL_EVENT_MOUSE_WHEEL){
        return !hit_video(s,e->wheel.mouse_x,e->wheel.mouse_y);
    }else if(e->type==SDL_EVENT_FINGER_DOWN||e->type==SDL_EVENT_FINGER_MOTION||e->type==SDL_EVENT_FINGER_UP||e->type==SDL_EVENT_FINGER_CANCELED){
        unsigned i=0;
        while(i<phone.contacts&&phone.fingers[i].fingerID!=e->tfinger.fingerID)i++;
        if(e->type==SDL_EVENT_FINGER_DOWN){
            if(!hit_video(s,e->tfinger.x*phone.layout.window_w,e->tfinger.y*phone.layout.window_h))return true;
            if(i==phone.contacts){
                if(i==ARRAY_LEN(phone.fingers))return true;
                phone.fingers[phone.contacts++]=e->tfinger;
            }
        }else{
            if(i==phone.contacts)return true;
            if(e->type==SDL_EVENT_FINGER_MOTION)phone.fingers[i]=e->tfinger;
            else phone.fingers[i]=phone.fingers[--phone.contacts];
            if(e->type==SDL_EVENT_FINGER_CANCELED){
                SDL_Event up=*e;
                up.tfinger.type=SDL_EVENT_FINGER_UP;up.tfinger.pressure=0;
                sc_input_manager_handle_event(&s->im,&up);
                return true;
            }
        }
    }
    return false;
}

void ld_frame_paint(struct sc_screen *s) {
    if(!ld_frame_enabled()||s->is_icon_active||phone.layout.height<=0)return;
    const struct ld_layout *g=&phone.layout;
    struct ld_art *a=&phone.art;
    float src_y[4]={0,g->cap_top,a->height-g->cap_bottom,(float)a->height};
    float dst_y[4]={0,g->cap_top,g->height-g->cap_bottom,g->height};
    if(!a->fit_screen){
        // At native aspect use a single draw call, with no seam through the glass.
        src_y[1]=dst_y[1]=a->height;
    }
    for(int i=0;i<(a->fit_screen?3:1);i++){
        SDL_FRect src={0,src_y[i],a->width,src_y[i+1]-src_y[i]};
        SDL_FRect dst=to_window(0,dst_y[i],a->width,dst_y[i+1]-dst_y[i]);
        float density=g->density;
        float left=roundf(dst.x*density),top=roundf(dst.y*density);
        float w=roundf((dst.x+dst.w)*density)-left,h=roundf((dst.y+dst.h)*density)-top;
        dst=(SDL_FRect){left,top,w,h};
        if(g->turn&1)dst=(SDL_FRect){left+(w-h)/2,top+(h-w)/2,h,w};
        SDL_RenderTextureRotated(s->renderer,a->texture,&src,&dst,90*g->turn,NULL,SDL_FLIP_NONE);
    }
}
