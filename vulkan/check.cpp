#define VK_NO_PROTOTYPES
#include <windows.h>
#include <vulkan/vulkan_core.h>
#include <cstdio>
#include <cstring>
#include <vector>
#include <cassert>
int main(){
    HMODULE vk=LoadLibraryExW(L"vulkan-1.dll",nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);assert(vk);
#define LOAD(f) auto f=(PFN_##f)GetProcAddress(vk,#f);assert(f)
    LOAD(vkCreateInstance); LOAD(vkEnumeratePhysicalDevices);LOAD(vkGetPhysicalDeviceProperties);
    LOAD(vkGetPhysicalDeviceQueueFamilyProperties);LOAD(vkEnumerateDeviceExtensionProperties);
    LOAD(vkCreateDevice);LOAD(vkDeviceWaitIdle);LOAD(vkDestroyDevice);LOAD(vkDestroyInstance);
    VkApplicationInfo app{VK_STRUCTURE_TYPE_APPLICATION_INFO};app.apiVersion=VK_API_VERSION_1_3;
    VkInstanceCreateInfo ci{VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO};ci.pApplicationInfo=&app;
    VkInstance inst{};assert(vkCreateInstance(&ci,nullptr,&inst)==VK_SUCCESS);
    uint32_t n=0;assert(vkEnumeratePhysicalDevices(inst,&n,nullptr)==VK_SUCCESS&&n>0);
    std::vector<VkPhysicalDevice> gpu(n);assert(vkEnumeratePhysicalDevices(inst,&n,gpu.data())==VK_SUCCESS);
    for(auto d:gpu){
        VkPhysicalDeviceProperties prop{};vkGetPhysicalDeviceProperties(d,&prop);
        printf("GPU %s\n",prop.deviceName);
        assert(vkEnumerateDeviceExtensionProperties(d,nullptr,&n,nullptr)==VK_SUCCESS&&n>1);
        std::vector<VkExtensionProperties> list(n);
        uint32_t one=1;assert(vkEnumerateDeviceExtensionProperties(d,nullptr,&one,list.data())==VK_INCOMPLETE&&one==1);
        assert(vkEnumerateDeviceExtensionProperties(d,nullptr,&n,list.data())==VK_SUCCESS&&n==list.size());
        for(auto& e:list)printf("EXT %s %u\n",e.extensionName,e.specVersion);
        vkGetPhysicalDeviceQueueFamilyProperties(d,&n,nullptr);assert(n);
        std::vector<VkQueueFamilyProperties> queues(n);vkGetPhysicalDeviceQueueFamilyProperties(d,&n,queues.data());
        uint32_t index=0;while(index<n&&!(queues[index].queueFlags&VK_QUEUE_GRAPHICS_BIT))index++;
        assert(index<n);
        float priority=1;VkDeviceQueueCreateInfo q{VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO};
        q.queueFamilyIndex=index;q.queueCount=1;q.pQueuePriorities=&priority;
        VkDeviceCreateInfo info{VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO};info.queueCreateInfoCount=1;info.pQueueCreateInfos=&q;
        VkDevice dev{};assert(vkCreateDevice(d,&info,nullptr,&dev)==VK_SUCCESS);
        assert(vkDeviceWaitIdle(dev)==VK_SUCCESS);vkDestroyDevice(dev,nullptr);
    }
    vkDestroyInstance(inst,nullptr);puts("PASS");return 0;
}
