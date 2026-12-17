// Windows target adapter for clang-cl without a bundled compiler-rt CPU dispatcher.
// Keep the upstream nanors SIMD implementations and their selection order.
#pragma once
#include <windows.h>
#include <intrin.h>
#include <string.h>
#include <malloc.h>
static inline int desk_cpu_supports(const char *feature) {
    int id[4]={0};
    __cpuid(id,0);
    int max=id[0];
    if(!strcmp(feature,"ssse3")){
        __cpuid(id,1);
        return (id[2] & (1<<9))!=0;
    }
    if(max<7)return 0;
    __cpuidex(id,7,0);
    if(!strcmp(feature,"gfni"))return (id[2] & (1<<8))!=0;
    if(!strcmp(feature,"avx2"))return IsProcessorFeaturePresent(PF_AVX2_INSTRUCTIONS_AVAILABLE);
    if(!strcmp(feature,"avx512f")){
        const unsigned required=(1u<<16)|(1u<<17)|(1u<<30)|(1u<<31);
        return IsProcessorFeaturePresent(PF_AVX512F_INSTRUCTIONS_AVAILABLE) && ((unsigned)id[1]&required)==required;
    }
    return 0;
}
#define __builtin_cpu_supports(feature) desk_cpu_supports(feature)
