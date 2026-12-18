#define NOMINMAX
#define VK_NO_PROTOTYPES
#include <windows.h>
extern "C" {
#include <vulkan/vk_layer.h>
}
#include <algorithm>
#include <cstring>
#include <cstdio>
#include <atomic>
#include <mutex>
#include <unordered_map>
#include <vector>

// Local Vulkan layer. Do not change present calls, NGX, game resources, or synchronization.
// Allow Streamline to select its non-metered path during extension discovery.
namespace {
struct Instance {
    VkInstance handle;
    PFN_vkGetInstanceProcAddr next;
    PFN_GetPhysicalDeviceProcAddr physical;
    PFN_vkEnumerateDeviceExtensionProperties enumerate;
    PFN_vkGetPhysicalDeviceProperties properties;
    PFN_vkDestroyInstance destroy;
};
struct Device {
    PFN_vkGetDeviceProcAddr next;
    PFN_vkDestroyDevice destroy;
};
std::mutex lock;
std::unordered_map<void*,Instance> instances;
std::unordered_map<void*,Device> devices;
void* key(const void* h){ return h ? *static_cast<void* const*>(h) : nullptr; }
Instance lookup(const void* h){
    std::lock_guard<std::mutex> guard(lock);
    auto it=instances.find(key(h));return it==instances.end()?Instance{}:it->second;
}
Device deviceInfo(VkDevice h){
    std::lock_guard<std::mutex> guard(lock);
    auto it=devices.find(key(h));return it==devices.end()?Device{}:it->second;
}
bool target(){
    wchar_t path[1024]={},expected[1024]={};
    DWORD n=GetModuleFileNameW(nullptr,path,1024),m=GetEnvironmentVariableW(L"FRAMEDECK_VK_TARGET",expected,1024);
    return n&&n<1024&&n==m&&!_wcsicmp(path,expected);
}
void note(const char* message){
    static std::atomic<unsigned> lines{0};
    if(lines.fetch_add(1)>=50||!target())return;
    wchar_t path[1024]={};auto n=GetEnvironmentVariableW(L"FRAMEDECK_VK_LOG",path,1024);
    if(!n||n>=1024)return;
    FILE* f=nullptr;
    if(!_wfopen_s(&f,path,L"a")&&f){fprintf(f,"%lu %s\n",GetCurrentProcessId(),message);fclose(f);}
}
template<typename T> T* info(const void* chain,VkStructureType type){
    for(auto* n=static_cast<const VkBaseInStructure*>(chain);n;n=n->pNext){
        if(n->sType!=type)continue;
        auto* p=reinterpret_cast<T*>(const_cast<VkBaseInStructure*>(n));
        if(p->function==VK_LAYER_LINK_INFO)return p;
    }
    return nullptr;
}
VKAPI_ATTR VkResult VKAPI_CALL makeInstance(const VkInstanceCreateInfo* ci,const VkAllocationCallbacks* alloc,VkInstance* out){
    auto* link=info<VkLayerInstanceCreateInfo>(ci->pNext,VK_STRUCTURE_TYPE_LOADER_INSTANCE_CREATE_INFO);
    if(!link||!link->u.pLayerInfo)return VK_ERROR_INITIALIZATION_FAILED;
    auto* p=link->u.pLayerInfo;
    auto next=p->pfnNextGetInstanceProcAddr;
    auto phys=p->pfnNextGetPhysicalDeviceProcAddr;
    auto fn=(PFN_vkCreateInstance)next(nullptr,"vkCreateInstance");
    if(!fn)return VK_ERROR_INITIALIZATION_FAILED;
    link->u.pLayerInfo=p->pNext;
    VkResult r=fn(ci,alloc,out);
    if(r!=VK_SUCCESS)return r;
    Instance s{*out,next,phys,(PFN_vkEnumerateDeviceExtensionProperties)next(*out,"vkEnumerateDeviceExtensionProperties"),
        (PFN_vkGetPhysicalDeviceProperties)next(*out,"vkGetPhysicalDeviceProperties"),
        (PFN_vkDestroyInstance)next(*out,"vkDestroyInstance")};
    try{std::lock_guard<std::mutex> guard(lock);instances.emplace(key(*out),s);}
    catch(...){s.destroy(*out,alloc);return VK_ERROR_OUT_OF_HOST_MEMORY;}
    note("Vulkan instance created");
    return r;
}
VKAPI_ATTR void VKAPI_CALL dropInstance(VkInstance h,const VkAllocationCallbacks* a){
    auto s=lookup(h);if(!s.destroy)return;
    {std::lock_guard<std::mutex> guard(lock);instances.erase(key(h));}
    s.destroy(h,a);
}
VKAPI_ATTR VkResult VKAPI_CALL enumerate(VkPhysicalDevice h,const char* name,uint32_t* count,VkExtensionProperties* out){
    auto s=lookup(h);if(!s.enumerate)return VK_ERROR_INITIALIZATION_FAILED;
    if(name||!count||!target()||!s.properties)return s.enumerate(h,name,count,out);
    VkPhysicalDeviceProperties gpu{};s.properties(h,&gpu);
    if(gpu.vendorID!=0x10de||!strstr(gpu.deviceName,"RTX 3080"))return s.enumerate(h,name,count,out);
    try{
        uint32_t n=0;auto r=s.enumerate(h,nullptr,&n,nullptr);
        if(r!=VK_SUCCESS||!n||n>16384)return s.enumerate(h,name,count,out);
        std::vector<VkExtensionProperties> all(n);
        r=s.enumerate(h,nullptr,&n,all.data());
        if(r!=VK_SUCCESS)return s.enumerate(h,name,count,out);
        all.resize(n);
        auto end=std::remove_if(all.begin(),all.end(),[](const VkExtensionProperties& e){
            return !strcmp(e.extensionName,VK_NV_PRESENT_METERING_EXTENSION_NAME);
        });
        if(end!=all.end()){
            static std::atomic<bool> logged{false};
            if(!logged.exchange(true))note("RTX 3080: optional VK_NV_present_metering excluded during device discovery");
            all.erase(end,all.end());
        }
        if(!out){*count=(uint32_t)all.size();return VK_SUCCESS;}
        *count=std::min(*count,(uint32_t)all.size());
        std::copy_n(all.begin(),*count,out);
        return *count<all.size()?VK_INCOMPLETE:VK_SUCCESS;
    }catch(...){return VK_ERROR_OUT_OF_HOST_MEMORY;}
}
VKAPI_ATTR VkResult VKAPI_CALL makeDevice(VkPhysicalDevice h,const VkDeviceCreateInfo* ci,const VkAllocationCallbacks* alloc,VkDevice* out){
    auto* link=info<VkLayerDeviceCreateInfo>(ci->pNext,VK_STRUCTURE_TYPE_LOADER_DEVICE_CREATE_INFO);
    auto s=lookup(h);
    if(!link||!link->u.pLayerInfo||!s.handle)return VK_ERROR_INITIALIZATION_FAILED;
    auto* p=link->u.pLayerInfo;
    auto next=p->pfnNextGetDeviceProcAddr;
    auto fn=(PFN_vkCreateDevice)p->pfnNextGetInstanceProcAddr(s.handle,"vkCreateDevice");
    if(!fn)return VK_ERROR_INITIALIZATION_FAILED;
    link->u.pLayerInfo=p->pNext;
    bool request=false;
    for(uint32_t i=0;i<ci->enabledExtensionCount;i++)
        if(!strcmp(ci->ppEnabledExtensionNames[i],VK_NV_PRESENT_METERING_EXTENSION_NAME))request=true;
    note(request?"Device explicitly requires metering; left request intact":"Device requested without NV metering");
    auto r=fn(h,ci,alloc,out);
    if(r!=VK_SUCCESS){note("Device creation failed");return r;}
    Device d{next,(PFN_vkDestroyDevice)next(*out,"vkDestroyDevice")};
    try{std::lock_guard<std::mutex> guard(lock);devices.emplace(key(*out),d);}
    catch(...){d.destroy(*out,alloc);return VK_ERROR_OUT_OF_HOST_MEMORY;}
    note("Device creation succeeded");return r;
}
VKAPI_ATTR void VKAPI_CALL dropDevice(VkDevice h,const VkAllocationCallbacks* a){
    auto d=deviceInfo(h);if(!d.destroy)return;
    {std::lock_guard<std::mutex> guard(lock);devices.erase(key(h));}
    d.destroy(h,a);
}
#define ENTRY(n,f) if(!strcmp(name,#n))return (PFN_vkVoidFunction)f
VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL devProc(VkDevice h,const char* name){
    ENTRY(vkGetDeviceProcAddr,devProc);
    ENTRY(vkDestroyDevice,dropDevice);
    auto d=deviceInfo(h);return d.next?d.next(h,name):nullptr;
}
VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL instProc(VkInstance h,const char* name){
    ENTRY(vkGetInstanceProcAddr,instProc);
    ENTRY(vkGetDeviceProcAddr,devProc);
    ENTRY(vkCreateInstance,makeInstance);
    ENTRY(vkDestroyInstance,dropInstance);
    ENTRY(vkEnumerateDeviceExtensionProperties,enumerate);
    ENTRY(vkCreateDevice,makeDevice);
    ENTRY(vkDestroyDevice,dropDevice);
    auto s=lookup(h);return s.next?s.next(h,name):nullptr;
}
VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL physicalProc(VkInstance h,const char* name){
    ENTRY(vkEnumerateDeviceExtensionProperties,enumerate);
    auto s=lookup(h);return s.physical?s.physical(h,name):nullptr;
}
}
#pragma comment(linker, "/export:vkNegotiateLoaderLayerInterfaceVersion")
extern "C" VkResult VKAPI_CALL vkNegotiateLoaderLayerInterfaceVersion(VkNegotiateLayerInterface* p){
    if(!p||p->loaderLayerInterfaceVersion<2)return VK_ERROR_INITIALIZATION_FAILED;
    p->loaderLayerInterfaceVersion=2;
    p->pfnGetInstanceProcAddr=instProc;p->pfnGetDeviceProcAddr=devProc;p->pfnGetPhysicalDeviceProcAddr=physicalProc;
    return VK_SUCCESS;
}
