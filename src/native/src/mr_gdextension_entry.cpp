#include "gdextension_interface.h"
#include "mr_native_api.h"

#include <cstdint>
#include <cstring>
#include <new>

namespace {

// Opaque stack storage matching Godot 4.x 64-bit String / StringName ABI size (8 bytes on 64-bit, padded generously).
struct alignas(8) GdStringStorage {
    uint8_t data[16] = {};
};

struct alignas(8) GdStringNameStorage {
    uint8_t data[16] = {};
};

struct GdApi {
    GDExtensionClassLibraryPtr library = nullptr;
    GDExtensionInterfaceStringNewWithUtf8Chars string_new = nullptr;
    GDExtensionInterfaceStringNameNewWithUtf8Chars string_name_new = nullptr;
    GDExtensionInterfaceVariantGetPtrDestructor variant_get_ptr_destructor = nullptr;
    GDExtensionInterfaceGetVariantFromTypeConstructor get_variant_from_type = nullptr;
    GDExtensionInterfaceClassdbConstructObject2 classdb_construct_object2 = nullptr;
    GDExtensionInterfaceObjectSetInstance object_set_instance = nullptr;
    GDExtensionInterfaceClassdbRegisterExtensionClass6 register_class6 = nullptr;
    GDExtensionInterfaceClassdbRegisterExtensionClass4 register_class4 = nullptr;
    GDExtensionInterfaceClassdbRegisterExtensionClassMethod register_method = nullptr;
    GDExtensionInterfaceClassdbUnregisterExtensionClass unregister_class = nullptr;

    GDExtensionPtrDestructor string_dtor = nullptr;
    GDExtensionPtrDestructor string_name_dtor = nullptr;
    GDExtensionVariantFromTypeConstructorFunc variant_from_int = nullptr;
    GDExtensionVariantFromTypeConstructorFunc variant_from_bool = nullptr;
    GDExtensionVariantFromTypeConstructorFunc variant_from_string = nullptr;
};

GdApi g_api;
bool g_registered = false;

class ScopedStringName {
public:
    explicit ScopedStringName(const char* text) {
        if (g_api.string_name_new != nullptr) {
            g_api.string_name_new(&storage_, text);
            valid_ = true;
        }
    }
    ~ScopedStringName() {
        if (valid_ && g_api.string_name_dtor != nullptr) {
            g_api.string_name_dtor(&storage_);
        }
    }
    ScopedStringName(const ScopedStringName&) = delete;
    ScopedStringName& operator=(const ScopedStringName&) = delete;
    ScopedStringName(ScopedStringName&&) = delete;
    ScopedStringName& operator=(ScopedStringName&&) = delete;
    GDExtensionStringNamePtr ptr() { return &storage_; }
    GDExtensionConstStringNamePtr const_ptr() const { return &storage_; }

private:
    GdStringNameStorage storage_;
    bool valid_ = false;
};

class ScopedString {
public:
    explicit ScopedString(const char* text) {
        if (g_api.string_new != nullptr) {
            g_api.string_new(&storage_, text);
            valid_ = true;
        }
    }
    ~ScopedString() {
        if (valid_ && g_api.string_dtor != nullptr) {
            g_api.string_dtor(&storage_);
        }
    }
    ScopedString(const ScopedString&) = delete;
    ScopedString& operator=(const ScopedString&) = delete;
    ScopedString(ScopedString&&) = delete;
    ScopedString& operator=(ScopedString&&) = delete;
    GDExtensionStringPtr ptr() { return &storage_; }
    GDExtensionConstStringPtr const_ptr() const { return &storage_; }

private:
    GdStringStorage storage_;
    bool valid_ = false;
};

struct MrNativeRuntimeInstance {
    int32_t marker = MR_NATIVE_ABI_VERSION;
};

GDExtensionObjectPtr create_runtime_instance(void* /*p_class_userdata*/, GDExtensionBool /*p_notify_postinitialize*/) {
    if (g_api.classdb_construct_object2 == nullptr || g_api.object_set_instance == nullptr) {
        return nullptr;
    }

    ScopedStringName parent_name("Object");
    ScopedStringName class_name("MrNativeRuntime");
    GDExtensionObjectPtr obj = g_api.classdb_construct_object2(parent_name.const_ptr());
    if (obj == nullptr) {
        return nullptr;
    }

    auto* instance = new (std::nothrow) MrNativeRuntimeInstance();
    if (instance == nullptr) {
        return nullptr;
    }
    g_api.object_set_instance(obj, class_name.const_ptr(), instance);
    return obj;
}

void free_runtime_instance(void* /*p_class_userdata*/, GDExtensionClassInstancePtr p_instance) {
    delete static_cast<MrNativeRuntimeInstance*>(p_instance);
}

enum MethodId : uintptr_t {
    kMethodGetAbiVersion = 1,
    kMethodHasSphSolver = 2,
    kMethodHasLibavEncoder = 3,
    kMethodGetLibavVersion = 4,
    kMethodGetBuildInfo = 5
};

void dispatch_runtime_call(
    void* method_userdata,
    GDExtensionClassInstancePtr /*p_instance*/,
    const GDExtensionConstVariantPtr* /*p_args*/,
    GDExtensionInt p_argument_count,
    GDExtensionVariantPtr r_return,
    GDExtensionCallError* r_error) {
    if (p_argument_count != 0) {
        if (r_error != nullptr) {
            r_error->error = GDEXTENSION_CALL_ERROR_TOO_MANY_ARGUMENTS;
            r_error->expected = 0;
        }
        return;
    }

    if (r_error != nullptr) {
        r_error->error = GDEXTENSION_CALL_OK;
    }
    if (r_return == nullptr) {
        return;
    }

    const auto id = reinterpret_cast<uintptr_t>(method_userdata);
    switch (id) {
        case kMethodGetAbiVersion: {
            if (g_api.variant_from_int != nullptr) {
                int64_t v = mr_native_get_abi_version();
                g_api.variant_from_int(r_return, &v);
            }
            break;
        }
        case kMethodHasSphSolver: {
            if (g_api.variant_from_bool != nullptr) {
                GDExtensionBool b = mr_native_has_sph_solver() != 0 ? 1 : 0;
                g_api.variant_from_bool(r_return, &b);
            }
            break;
        }
        case kMethodHasLibavEncoder: {
            if (g_api.variant_from_bool != nullptr) {
                GDExtensionBool b = mr_native_has_libav_encoder() != 0 ? 1 : 0;
                g_api.variant_from_bool(r_return, &b);
            }
            break;
        }
        case kMethodGetLibavVersion: {
            if (g_api.variant_from_string != nullptr) {
                char buf[128] = {};
                mr_native_get_libav_version(buf, static_cast<int32_t>(sizeof(buf)));
                ScopedString s(buf);
                g_api.variant_from_string(r_return, s.ptr());
            }
            break;
        }
        case kMethodGetBuildInfo: {
            if (g_api.variant_from_string != nullptr) {
                char buf[256] = {};
                mr_native_get_build_info(buf, static_cast<int32_t>(sizeof(buf)));
                ScopedString s(buf);
                g_api.variant_from_string(r_return, s.ptr());
            }
            break;
        }
        default:
            break;
    }
}

void dispatch_runtime_ptrcall(
    void* method_userdata,
    GDExtensionClassInstancePtr /*p_instance*/,
    const GDExtensionConstTypePtr* /*p_args*/,
    GDExtensionTypePtr r_ret) {
    if (r_ret == nullptr) {
        return;
    }

    const auto id = reinterpret_cast<uintptr_t>(method_userdata);
    switch (id) {
        case kMethodGetAbiVersion:
            *static_cast<int64_t*>(r_ret) = mr_native_get_abi_version();
            break;
        case kMethodHasSphSolver:
            *static_cast<GDExtensionBool*>(r_ret) = mr_native_has_sph_solver() != 0 ? 1 : 0;
            break;
        case kMethodHasLibavEncoder:
            *static_cast<GDExtensionBool*>(r_ret) = mr_native_has_libav_encoder() != 0 ? 1 : 0;
            break;
        case kMethodGetLibavVersion: {
            char buf[128] = {};
            mr_native_get_libav_version(buf, static_cast<int32_t>(sizeof(buf)));
            if (g_api.string_dtor != nullptr) {
                g_api.string_dtor(r_ret);
            }
            g_api.string_new(r_ret, buf);
            break;
        }
        case kMethodGetBuildInfo: {
            char buf[256] = {};
            mr_native_get_build_info(buf, static_cast<int32_t>(sizeof(buf)));
            if (g_api.string_dtor != nullptr) {
                g_api.string_dtor(r_ret);
            }
            g_api.string_new(r_ret, buf);
            break;
        }
        default:
            break;
    }
}

void bind_static_zero_arg_method(
    const ScopedStringName& class_name,
    const char* method_name_cstr,
    MethodId id,
    GDExtensionVariantType return_type) {
    ScopedStringName method_name(method_name_cstr);
    ScopedStringName empty_sn("");
    ScopedString empty_s("");

    GDExtensionPropertyInfo ret_info = {};
    ret_info.type = return_type;
    ret_info.name = empty_sn.ptr();
    ret_info.class_name = empty_sn.ptr();
    ret_info.hint = 0;
    ret_info.hint_string = empty_s.ptr();
    ret_info.usage = 0;

    GDExtensionClassMethodInfo info = {};
    info.name = method_name.ptr();
    info.method_userdata = reinterpret_cast<void*>(static_cast<uintptr_t>(id));
    info.call_func = dispatch_runtime_call;
    info.ptrcall_func = dispatch_runtime_ptrcall;
    info.method_flags = GDEXTENSION_METHOD_FLAG_NORMAL | GDEXTENSION_METHOD_FLAG_STATIC;
    info.has_return_value = 1;
    info.return_value_info = &ret_info;
    info.return_value_metadata = GDEXTENSION_METHOD_ARGUMENT_METADATA_NONE;
    info.argument_count = 0;

    g_api.register_method(g_api.library, class_name.const_ptr(), &info);
}

void initialize_module(void* /*userdata*/, GDExtensionInitializationLevel p_level) {
    if (p_level != GDEXTENSION_INITIALIZATION_SCENE || g_registered) {
        return;
    }

    if (g_api.string_name_new == nullptr || g_api.string_new == nullptr || g_api.register_method == nullptr) {
        return;
    }

    ScopedStringName class_name("MrNativeRuntime");
    ScopedStringName parent_name("Object");

    if (g_api.register_class6 != nullptr) {
        GDExtensionClassCreationInfo6 info = {};
        info.is_virtual = 0;
        info.is_abstract = 0;
        info.is_exposed = 1;
        info.is_runtime = 0;
        info.create_instance_func = create_runtime_instance;
        info.free_instance_func = free_runtime_instance;
        g_api.register_class6(g_api.library, class_name.const_ptr(), parent_name.const_ptr(), &info);
        g_registered = true;
    } else if (g_api.register_class4 != nullptr) {
        GDExtensionClassCreationInfo4 info = {};
        info.is_virtual = 0;
        info.is_abstract = 0;
        info.is_exposed = 1;
        info.is_runtime = 0;
        info.create_instance_func = create_runtime_instance;
        info.free_instance_func = free_runtime_instance;
        g_api.register_class4(g_api.library, class_name.const_ptr(), parent_name.const_ptr(), &info);
        g_registered = true;
    }

    if (g_registered) {
        bind_static_zero_arg_method(class_name, "get_abi_version", kMethodGetAbiVersion, GDEXTENSION_VARIANT_TYPE_INT);
        bind_static_zero_arg_method(class_name, "has_sph_solver", kMethodHasSphSolver, GDEXTENSION_VARIANT_TYPE_BOOL);
        bind_static_zero_arg_method(class_name, "has_libav_encoder", kMethodHasLibavEncoder, GDEXTENSION_VARIANT_TYPE_BOOL);
        bind_static_zero_arg_method(class_name, "get_libav_version", kMethodGetLibavVersion, GDEXTENSION_VARIANT_TYPE_STRING);
        bind_static_zero_arg_method(class_name, "get_build_info", kMethodGetBuildInfo, GDEXTENSION_VARIANT_TYPE_STRING);
    }
}

void deinitialize_module(void* /*userdata*/, GDExtensionInitializationLevel p_level) {
    if (p_level != GDEXTENSION_INITIALIZATION_SCENE || !g_registered) {
        return;
    }
    if (g_api.unregister_class != nullptr) {
        ScopedStringName class_name("MrNativeRuntime");
        g_api.unregister_class(g_api.library, class_name.const_ptr());
    }
    g_registered = false;
}

template <typename Fn>
Fn load_proc(GDExtensionInterfaceGetProcAddress get_proc, const char* name) {
    return reinterpret_cast<Fn>(reinterpret_cast<void*>(get_proc(name)));
}

} // namespace

extern "C" {

MR_API GDExtensionBool modular_render_native_init(
    GDExtensionInterfaceGetProcAddress p_get_proc_address,
    GDExtensionClassLibraryPtr p_library,
    GDExtensionInitialization* r_initialization) {
    if (p_get_proc_address == nullptr || r_initialization == nullptr) {
        return 0;
    }

    g_api = {};
    g_api.library = p_library;
    g_api.string_new = load_proc<GDExtensionInterfaceStringNewWithUtf8Chars>(p_get_proc_address, "string_new_with_utf8_chars");
    g_api.string_name_new = load_proc<GDExtensionInterfaceStringNameNewWithUtf8Chars>(p_get_proc_address, "string_name_new_with_utf8_chars");
    g_api.variant_get_ptr_destructor = load_proc<GDExtensionInterfaceVariantGetPtrDestructor>(p_get_proc_address, "variant_get_ptr_destructor");
    g_api.get_variant_from_type = load_proc<GDExtensionInterfaceGetVariantFromTypeConstructor>(p_get_proc_address, "get_variant_from_type_constructor");
    g_api.classdb_construct_object2 = load_proc<GDExtensionInterfaceClassdbConstructObject2>(p_get_proc_address, "classdb_construct_object2");
    g_api.object_set_instance = load_proc<GDExtensionInterfaceObjectSetInstance>(p_get_proc_address, "object_set_instance");
    g_api.register_class6 = load_proc<GDExtensionInterfaceClassdbRegisterExtensionClass6>(p_get_proc_address, "classdb_register_extension_class6");
    g_api.register_class4 = load_proc<GDExtensionInterfaceClassdbRegisterExtensionClass4>(p_get_proc_address, "classdb_register_extension_class4");
    g_api.register_method = load_proc<GDExtensionInterfaceClassdbRegisterExtensionClassMethod>(p_get_proc_address, "classdb_register_extension_class_method");
    g_api.unregister_class = load_proc<GDExtensionInterfaceClassdbUnregisterExtensionClass>(p_get_proc_address, "classdb_unregister_extension_class");

    if (g_api.variant_get_ptr_destructor != nullptr) {
        g_api.string_dtor = g_api.variant_get_ptr_destructor(GDEXTENSION_VARIANT_TYPE_STRING);
        g_api.string_name_dtor = g_api.variant_get_ptr_destructor(GDEXTENSION_VARIANT_TYPE_STRING_NAME);
    }
    if (g_api.get_variant_from_type != nullptr) {
        g_api.variant_from_int = g_api.get_variant_from_type(GDEXTENSION_VARIANT_TYPE_INT);
        g_api.variant_from_bool = g_api.get_variant_from_type(GDEXTENSION_VARIANT_TYPE_BOOL);
        g_api.variant_from_string = g_api.get_variant_from_type(GDEXTENSION_VARIANT_TYPE_STRING);
    }

    r_initialization->initialize = initialize_module;
    r_initialization->deinitialize = deinitialize_module;
    r_initialization->userdata = nullptr;
    r_initialization->minimum_initialization_level = GDEXTENSION_INITIALIZATION_SCENE;
    return 1;
}

} // extern "C"
