// Compiled only into LinkDesk.FrameCheck.exe, in the phone_frame.c unit.
// Exercise the actual input decisions, SDL window movement and position readback.
// All coordinates are local test data. No OS key, cursor or button simulation.
void ld_test_gestures(struct sc_screen *s) {
    static int last=0;
    const char *dir=getenv("LINKDESK_FRAME_TEST_DIR");
    if(!dir||!s->window_shown||strncmp(SDL_GetWindowTitle(s->window),"LinkDesk-Frame-Check",20))return;
    char path[512];
    snprintf(path,sizeof path,"%s/drag-request",dir);
    FILE *f=fopen(path,"rt");
    if(!f)return;
    int seq=0,kind=0,dx=0,dy=0;
    int fields=fscanf(f,"%d %d %d %d",&seq,&kind,&dx,&dy);
    fclose(f);
    if(fields!=4||seq<1||seq==last||kind<1||kind>5||abs(dx)>200||abs(dy)>200)return;
    last=seq;
    if(kind==5){
        // Simulate the native Alt context bit for this private test window only.
        SendMessageW(native_window(s->window),WM_SYSKEYDOWN,VK_F4,(LPARAM)(1U<<29));
        return;
    }
    bool ok=true;
    SDL_Keymod mods=kind==1?SDL_KMOD_LALT:SDL_KMOD_NONE;
    SDL_Event e={0};
    e.button.type=SDL_EVENT_MOUSE_BUTTON_DOWN;
    e.button.button=kind==1?SDL_BUTTON_LEFT:SDL_BUTTON_RIGHT;
    e.button.x=s->rect.x+s->rect.w*.39f;
    e.button.y=s->rect.y+s->rect.h*.61f;
    e.button.clicks=1;
    e.button.down=true;
    e.button.windowID=SDL_GetWindowID(s->window);
    int x0=0,y0=0,x1=0,y1=0;
    ok=SDL_GetWindowPosition(s->window,&x0,&y0);
    SDL_FPoint origin={150,240},target={150+dx,240+dy};
    ok=drag_window(s,&e,origin,mods)&&ok;
    if(kind!=3){
        SDL_Event move={.type=SDL_EVENT_MOUSE_MOTION};
        ok=drag_window(s,&move,target,mods)&&ok;
    }
    if(kind==4){
        SDL_Event lost={.type=SDL_EVENT_WINDOW_FOCUS_LOST};
        drag_window(s,&lost,target,mods);
        ok=ok&&!phone.drag_press.button;
    }else{
        e.button.type=SDL_EVENT_MOUSE_BUTTON_UP;e.button.down=false;
        ok=drag_window(s,&e,target,SDL_KMOD_NONE)&&ok;
    }
    ok=ok&&!phone.drag_press.button&&SDL_GetWindowPosition(s->window,&x1,&y1);
    int corners=0,center=0;
    if(ld_frame_enabled()){
        const SDL_FRect *r=&phone.layout.outer;
        SDL_Point point={(int)(r->x+r->w/2),(int)(r->y+r->h/2)};
        center=on_hit(s->window,&point,s)==SDL_HITTEST_NORMAL;
        // Only opaque pixels of the real Win32 region are reachable.
        HWND h=native_window(s->window);
        HRGN rg=CreateRectRgn(0,0,0,0);
        if(rg&&GetWindowRgn(h,rg)==COMPLEXREGION){
            SDL_HitTestResult types[]={SDL_HITTEST_RESIZE_TOPLEFT,SDL_HITTEST_RESIZE_TOPRIGHT,
                SDL_HITTEST_RESIZE_BOTTOMLEFT,SDL_HITTEST_RESIZE_BOTTOMRIGHT};
            for(int c=0;c<4;c++){
                bool found=false;
                for(int i=1;i<MIN(r->w,r->h)*.14f&&!found;i++){
                    point.x=(int)(r->x+(c&1?r->w-i:i));point.y=(int)(r->y+(c&2?r->h-i:i));
                    if(PtInRegion(rg,point.x,point.y)&&on_hit(s->window,&point,s)==types[c])found=true;
                }
                // Send a sizing proposal only to this test renderer. Windows
                // should accept the aspect and hold the opposite corner still.
                WPARAM edges[]={WMSZ_TOPLEFT,WMSZ_TOPRIGHT,WMSZ_BOTTOMLEFT,WMSZ_BOTTOMRIGHT};
                RECT rect={-648,80,-104,393};
                bool sized=SendMessageW(h,WM_SIZING,edges[c],(LPARAM)&rect)==TRUE;
                bool anchored=(c&1?rect.left==-648:rect.right==-104)&&(c&2?rect.top==80:rect.bottom==393);
                float width=rect.right-rect.left,height=rect.bottom-rect.top;
                float error=fabsf(width*r->h-height*r->w)/MAX(r->h,r->w);
                if(found&&sized&&anchored&&error<1.1f)corners++;
            }
        }
        if(rg)DeleteObject(rg);
    }
    snprintf(path,sizeof path,"%s/drag-result",dir);
    f=fopen(path,"wt");
    if(f){
        fprintf(f,"%d %d %d %d %d %d\n",seq,ok,x1-x0,y1-y0,corners,center);
        fclose(f);
    }
}
