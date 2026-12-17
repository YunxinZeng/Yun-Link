// AndroidDesk 2026-12-17. Native interactive contacts, one complete frame per submission.
// Flattened record = ID, X, Y, kind, pressure, width, height. IDs remain stable across reordering.
API InjectDeskFrame(const int* input,int n){
    if(!input||n<1||n>20)return ERROR_INVALID_PARAMETER;
    static const BOOL ready=InitializeTouchInjection(32,TOUCH_FEEDBACK_INDIRECT);
    if(!ready)return ERROR_NOT_SUPPORTED;
    POINTER_TOUCH_INFO points[20]={};
    for(int i=0;i<n;i++,input+=7){
        auto& touch=points[i];auto& p=touch.pointerInfo;
        p.pointerType=PT_TOUCH;p.pointerId=1+input[0];
        p.ptPixelLocation={input[1],input[2]};
        switch(input[3]){
          case 0:p.pointerFlags=POINTER_FLAG_DOWN|POINTER_FLAG_INRANGE|POINTER_FLAG_INCONTACT;break;
          case 1:p.pointerFlags=POINTER_FLAG_UPDATE|POINTER_FLAG_INRANGE|POINTER_FLAG_INCONTACT;break;
          case 2:p.pointerFlags=POINTER_FLAG_UP;break;
          case 3:p.pointerFlags=POINTER_FLAG_UP|POINTER_FLAG_CANCELED;break;
          default:return ERROR_INVALID_PARAMETER;
        }
        touch.touchFlags=TOUCH_FLAG_NONE;
        touch.touchMask=TOUCH_MASK_CONTACTAREA|TOUCH_MASK_PRESSURE;
        touch.pressure=input[4];
        LONG dx=input[5]/2,dy=input[6]/2;
        touch.rcContact={input[1]-dx,input[2]-dy,input[1]+dx,input[2]+dy};
    }
    for(int retry=0;retry<4;++retry){
        if(InjectTouchInput(n,points))return ERROR_SUCCESS;
        DWORD error=GetLastError();
        if(error!=ERROR_NOT_READY)return error;
        Sleep(1);
    }
    return ERROR_NOT_READY;
}
