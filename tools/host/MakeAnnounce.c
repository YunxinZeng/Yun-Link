// SPDX-License-Identifier: GPL-3.0-only
// Offline test vector. Input initialization follows moonlight-common-c/tests/Ds5HapticsNegotiationTest.c.
// Use the exact V+ SDP generator and its RTSP serializer. No socket, no session emulation.
#include "Limelight-internal.h"
#include "Rtsp.h"
#include <stdio.h>
int main(int argc,char **argv) {
    if(argc != 3) return 1;
    WSADATA ws;
    if (WSAStartup(MAKEWORD(2,2),&ws)) return 2;
    AppVersionQuad[0]=7;
    AppVersionQuad[1]=1;
    AppVersionQuad[2]=431;
    AppVersionQuad[3]=-1;
    RemoteAddr.ss_family=AF_INET;
    ((struct sockaddr_in*)&RemoteAddr)->sin_addr.s_addr=htonl(INADDR_LOOPBACK);
    VideoPortNumber=47998;
    RtspPortNumber=48010;
    if (!strcmp(argv[2],"h264")) NegotiatedVideoFormat=VIDEO_FORMAT_H264;
    else if (!strcmp(argv[2],"hevc")) NegotiatedVideoFormat=VIDEO_FORMAT_H265;
    else if (!strcmp(argv[2],"av1")) NegotiatedVideoFormat=VIDEO_FORMAT_AV1_MAIN8;
    else return 6;
    NegotiatedAudioCodec=AUDIO_CODEC_OPUS;
    LiInitializeStreamConfiguration(&StreamConfig);
    StreamConfig.width=3440;
    StreamConfig.height=1440;
    StreamConfig.fps=165;
    StreamConfig.bitrate=85000;
    StreamConfig.packetSize=1392;
    StreamConfig.audioConfiguration=AUDIO_CONFIGURATION_STEREO;
    StreamConfig.streamingRemotely=STREAM_CFG_LOCAL;
    EncryptionFeaturesSupported=SS_ENC_CONTROL_V2;
    int length=0,size=0;
    char *payload=getSdpPayloadForStreamConfig(14,&length);
    if(!payload || length<=0) return 3;
    char count[16];
    snprintf(count,sizeof(count),"%d",length);
    OPTION_ITEM content={0,"Content-length",count,NULL};
    OPTION_ITEM type={0,"Content-type","application/sdp",&content};
    OPTION_ITEM seq={0,"CSeq","1",&type};
    RTSP_MESSAGE msg;
    createRtspRequest(&msg,NULL,0,"ANNOUNCE","streamid=video","RTSP/1.0",1,&seq,payload,length);
    char *data=serializeRtspMessage(&msg,&size);
    if(!data || size<=0) return 4;
    FILE *out=fopen(argv[1],"wb");
    if (!out || fwrite(data,1,size,out)!=(size_t)size || fclose(out)) return 5;
    free(data);
    free(payload);
    WSACleanup();
    return 0;
}
