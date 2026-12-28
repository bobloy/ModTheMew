; ModTheMew version.dll forwarding thunks
; Each export jumps through the function pointer loaded by version.c

extern pfn_GetFileVersionInfoA:qword
extern pfn_GetFileVersionInfoByHandle:qword
extern pfn_GetFileVersionInfoExA:qword
extern pfn_GetFileVersionInfoExW:qword
extern pfn_GetFileVersionInfoSizeA:qword
extern pfn_GetFileVersionInfoSizeExA:qword
extern pfn_GetFileVersionInfoSizeExW:qword
extern pfn_GetFileVersionInfoSizeW:qword
extern pfn_GetFileVersionInfoW:qword
extern pfn_VerFindFileA:qword
extern pfn_VerFindFileW:qword
extern pfn_VerInstallFileA:qword
extern pfn_VerInstallFileW:qword
extern pfn_VerLanguageNameA:qword
extern pfn_VerLanguageNameW:qword
extern pfn_VerQueryValueA:qword
extern pfn_VerQueryValueW:qword

.code

fwd_GetFileVersionInfoA         proc
    jmp qword ptr [pfn_GetFileVersionInfoA]
fwd_GetFileVersionInfoA         endp

fwd_GetFileVersionInfoByHandle  proc
    jmp qword ptr [pfn_GetFileVersionInfoByHandle]
fwd_GetFileVersionInfoByHandle  endp

fwd_GetFileVersionInfoExA       proc
    jmp qword ptr [pfn_GetFileVersionInfoExA]
fwd_GetFileVersionInfoExA       endp

fwd_GetFileVersionInfoExW       proc
    jmp qword ptr [pfn_GetFileVersionInfoExW]
fwd_GetFileVersionInfoExW       endp

fwd_GetFileVersionInfoSizeA     proc
    jmp qword ptr [pfn_GetFileVersionInfoSizeA]
fwd_GetFileVersionInfoSizeA     endp

fwd_GetFileVersionInfoSizeExA   proc
    jmp qword ptr [pfn_GetFileVersionInfoSizeExA]
fwd_GetFileVersionInfoSizeExA   endp

fwd_GetFileVersionInfoSizeExW   proc
    jmp qword ptr [pfn_GetFileVersionInfoSizeExW]
fwd_GetFileVersionInfoSizeExW   endp

fwd_GetFileVersionInfoSizeW     proc
    jmp qword ptr [pfn_GetFileVersionInfoSizeW]
fwd_GetFileVersionInfoSizeW     endp

fwd_GetFileVersionInfoW         proc
    jmp qword ptr [pfn_GetFileVersionInfoW]
fwd_GetFileVersionInfoW         endp

fwd_VerFindFileA                proc
    jmp qword ptr [pfn_VerFindFileA]
fwd_VerFindFileA                endp

fwd_VerFindFileW                proc
    jmp qword ptr [pfn_VerFindFileW]
fwd_VerFindFileW                endp

fwd_VerInstallFileA             proc
    jmp qword ptr [pfn_VerInstallFileA]
fwd_VerInstallFileA             endp

fwd_VerInstallFileW             proc
    jmp qword ptr [pfn_VerInstallFileW]
fwd_VerInstallFileW             endp

fwd_VerLanguageNameA            proc
    jmp qword ptr [pfn_VerLanguageNameA]
fwd_VerLanguageNameA            endp

fwd_VerLanguageNameW            proc
    jmp qword ptr [pfn_VerLanguageNameW]
fwd_VerLanguageNameW            endp

fwd_VerQueryValueA              proc
    jmp qword ptr [pfn_VerQueryValueA]
fwd_VerQueryValueA              endp

fwd_VerQueryValueW              proc
    jmp qword ptr [pfn_VerQueryValueW]
fwd_VerQueryValueW              endp

end
