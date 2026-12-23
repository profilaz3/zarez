// Short-lived inventory process. No model, inference DLL or logical GPU
// device is needed. Driver startup and failures stay outside the WPF UI.
#define NOMINMAX
#define VK_NO_PROTOTYPES
#include <windows.h>
#include <dxgi.h>
#include <vulkan/vulkan_core.h>
#include <algorithm>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <string>
#include <vector>
#include "../recorder/adapter.hpp"

namespace {
struct Device {
    std::string name;
    uint64_t total=0, budget=0;
    bool dedicated=false, vulkan=false, known=false;
    adapter::Rank rank() const {return adapter::rank(dedicated,total,name);}
};
void consider(Device& choice,const Device& d) {
    if (!d.name.empty() && (choice.name.empty() || d.rank().betterThan(choice.rank()))) choice=d;
}
template<class T,class F> T function(F address) {
    T result=nullptr;
    static_assert(sizeof(result)==sizeof(address));
    std::memcpy(&result,&address,sizeof(result));
    return result;
}
struct Driver {
    HMODULE module=LoadLibraryExW(L"vulkan-1.dll",nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
    VkInstance instance=nullptr;
    PFN_vkGetInstanceProcAddr load=module?
        function<PFN_vkGetInstanceProcAddr>(GetProcAddress(module,"vkGetInstanceProcAddr")):nullptr;
    ~Driver() {
        if (instance && load) {
            auto destroy=function<PFN_vkDestroyInstance>(load(instance,"vkDestroyInstance"));
            if (destroy) destroy(instance,nullptr);
        }
        if (module) FreeLibrary(module);
    }
};
Device vulkanDevice() {
    Driver driver;
    if (!driver.load) return {};
    auto create=function<PFN_vkCreateInstance>(driver.load(nullptr,"vkCreateInstance"));
    if (!create) return {};
    VkApplicationInfo app{};
    app.sType=VK_STRUCTURE_TYPE_APPLICATION_INFO;
    app.pApplicationName="Zarez";
    app.apiVersion=VK_API_VERSION_1_1;
    VkInstanceCreateInfo init{};
    init.sType=VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO;
    init.pApplicationInfo=&app;
    if (create(&init,nullptr,&driver.instance)!=VK_SUCCESS) return {};
    auto proc=[&](const char* name){return driver.load(driver.instance,name);};
    auto enumerate=function<PFN_vkEnumeratePhysicalDevices>(proc("vkEnumeratePhysicalDevices"));
    auto properties=function<PFN_vkGetPhysicalDeviceProperties>(proc("vkGetPhysicalDeviceProperties"));
    auto heaps=function<PFN_vkGetPhysicalDeviceMemoryProperties2>(proc("vkGetPhysicalDeviceMemoryProperties2"));
    auto extensions=function<PFN_vkEnumerateDeviceExtensionProperties>(proc("vkEnumerateDeviceExtensionProperties"));
    auto families=function<PFN_vkGetPhysicalDeviceQueueFamilyProperties>(proc("vkGetPhysicalDeviceQueueFamilyProperties"));
    uint32_t count=0;
    if (!enumerate || !properties || !heaps || !families ||
        enumerate(driver.instance,&count,nullptr)!=VK_SUCCESS || !count || count>128) return {};
    std::vector<VkPhysicalDevice> cards(count);
    if (enumerate(driver.instance,&count,cards.data())!=VK_SUCCESS) return {};
    Device best;
    for (uint32_t i=0;i<count;++i) {
        auto card=cards[i];
        VkPhysicalDeviceProperties p{};
        properties(card,&p);
        bool discrete=p.deviceType==VK_PHYSICAL_DEVICE_TYPE_DISCRETE_GPU;
        if ((!discrete && p.deviceType!=VK_PHYSICAL_DEVICE_TYPE_INTEGRATED_GPU) ||
             p.apiVersion<VK_API_VERSION_1_1) continue;
        uint32_t n=0;
        families(card,&n,nullptr);
        if (!n || n>1024) continue;
        std::vector<VkQueueFamilyProperties> queues(n);
        families(card,&n,queues.data());
        if (std::none_of(queues.begin(),queues.end(),[](const auto& q){
            return q.queueCount && (q.queueFlags&VK_QUEUE_COMPUTE_BIT);
        })) continue;
        n=0;
        bool budget=false;
        if (extensions && extensions(card,nullptr,&n,nullptr)==VK_SUCCESS && n && n<=8192) {
            std::vector<VkExtensionProperties> list(n);
            if (extensions(card,nullptr,&n,list.data())==VK_SUCCESS)
                budget=std::any_of(list.begin(),list.end(),[](const auto& e){
                    return std::strcmp(e.extensionName,VK_EXT_MEMORY_BUDGET_EXTENSION_NAME)==0;
                });
        }
        VkPhysicalDeviceMemoryBudgetPropertiesEXT usage{};
        usage.sType=VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_MEMORY_BUDGET_PROPERTIES_EXT;
        VkPhysicalDeviceMemoryProperties2 report{};
        report.sType=VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_MEMORY_PROPERTIES_2;
        report.pNext=budget?&usage:nullptr;
        heaps(card,&report);
        Device d;
        d.name=p.deviceName;
        d.dedicated=discrete;
        d.vulkan=true;
        auto& memory=report.memoryProperties;
        // Never add a system-RAM heap to VRAM or combine different adapters.
        for (uint32_t j=0;j<memory.memoryHeapCount && j<VK_MAX_MEMORY_HEAPS;++j) {
            auto& heap=memory.memoryHeaps[j];
            if (!(heap.flags&VK_MEMORY_HEAP_DEVICE_LOCAL_BIT) || heap.size<=d.total) continue;
            d.total=heap.size;
            d.known=budget && usage.heapBudget[j]!=0;
            auto ceiling=std::min(heap.size,usage.heapBudget[j]);
            d.budget=ceiling-std::min(ceiling,usage.heapUsage[j]);
        }
        consider(best,d);
    }
    return best;
}
Device displayDevice() {
    IDXGIFactory1* factory=nullptr;
    if (FAILED(CreateDXGIFactory1(__uuidof(IDXGIFactory1),reinterpret_cast<void**>(&factory)))) return {};
    Device best;
    for (UINT n=0;n<128;++n) {
        IDXGIAdapter1* gpu=nullptr;
        if (FAILED(factory->EnumAdapters1(n,&gpu))) break;
        DXGI_ADAPTER_DESC1 desc{};
        auto code=gpu->GetDesc1(&desc);
        gpu->Release();
        if (FAILED(code) || (desc.Flags&DXGI_ADAPTER_FLAG_SOFTWARE)) continue;
        char label[512]{};
        if (!WideCharToMultiByte(CP_UTF8,0,desc.Description,-1,label,sizeof label,nullptr,nullptr)) continue;
        Device d;
        d.name=label;
        d.total=desc.DedicatedVideoMemory;
        d.dedicated=d.total>0;
        consider(best,d);
    }
    factory->Release();
    return best;
}
}

int main() {
    SetErrorMode(SEM_FAILCRITICALERRORS|SEM_NOGPFAULTERRORBOX);
    Device d=vulkanDevice();
    if (!d.vulkan) d=displayDevice();
    for (auto& ch:d.name) if (static_cast<unsigned char>(ch)<32) ch=' ';
    std::printf("Z1\t%d\t%d\t%llu\t%llu\t%d\t%s\n",int(d.vulkan),int(d.dedicated),
        static_cast<unsigned long long>(d.total),static_cast<unsigned long long>(d.budget),int(d.known),d.name.c_str());
    return 0;
}
