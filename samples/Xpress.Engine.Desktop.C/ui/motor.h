/* motor.h: capa de conexión entre la UI en C y el motor .NET (NativeAOT).
 * Carga motor.dll (Windows) o libmotor.so/.dylib (Linux/Mac) con la API nativa
 * de cada sistema y expone punteros a función tipados. Sin nada más: llamar
 * una función de la DLL es llamar C#. */
#ifndef MOTOR_H
#define MOTOR_H

#include <stddef.h>

#ifdef _WIN32
  #ifndef WIN32_LEAN_AND_MEAN
    #define WIN32_LEAN_AND_MEAN
  #endif
  #include <windows.h>
  typedef HMODULE motor_handle;
  static motor_handle motor_load(const char* name) { return LoadLibraryA(name); }
  static void* motor_sym(motor_handle h, const char* name) { return (void*)GetProcAddress(h, name); }
  static void motor_unload(motor_handle h) { FreeLibrary(h); }
#else
  #include <dlfcn.h>
  typedef void* motor_handle;
  static motor_handle motor_load(const char* name) { return dlopen(name, RTLD_NOW); }
  static void* motor_sym(motor_handle h, const char* name) { return dlsym(h, name); }
  static void motor_unload(motor_handle h) { dlclose(h); }
#endif

typedef int  (*Fn_Xpress_Version)(char* buf, int cap);
typedef int  (*Fn_Xpress_Drives)(char* buf, int cap);
typedef int  (*Fn_Xpress_List)(const char* path, char* buf, int cap);
typedef int  (*Fn_Xpress_Create)(char* err, int cap);
typedef int  (*Fn_Xpress_Targets)(char* buf, int cap);
typedef int  (*Fn_Xpress_Copy)(const char* source, const char* dests, char* err, int cap);
typedef int  (*Fn_Xpress_Progress)(char* buf, int cap);
typedef void (*Fn_Xpress_Cancel)(void);
typedef void (*Fn_Xpress_Pause)(void);
typedef void (*Fn_Xpress_Resume)(void);
typedef int  (*Fn_Xpress_Log)(char* buf, int cap);
typedef void (*Fn_Xpress_Dispose)(void);

typedef struct {
    motor_handle dll;
    Fn_Xpress_Version    version;
    Fn_Xpress_Drives     drives;
    Fn_Xpress_List       list;
    Fn_Xpress_Create     create;
    Fn_Xpress_Targets    targets;
    Fn_Xpress_Copy       copy;
    Fn_Xpress_Progress   progress;
    Fn_Xpress_Cancel     cancel;
    Fn_Xpress_Pause      pause;
    Fn_Xpress_Resume     resume;
    Fn_Xpress_Log        log;
    Fn_Xpress_Dispose    dispose;
} Motor;

/* Carga la DLL, resuelve todas las funciones y crea el motor .NET.
 * Devuelve 0 si todo cargó; -1 si faltó la DLL o alguna función. */
static int motor_open(Motor* m)
{
#ifdef _WIN32
    m->dll = motor_load("motor.dll");
#else
    m->dll = motor_load("./libmotor.so");
    if (!m->dll) m->dll = motor_load("./libmotor.dylib");
#endif
    if (!m->dll) return -1;

    #define MOTOR_SYM(field, Name) \
        m->field = (Fn_##Name)motor_sym(m->dll, #Name); \
        if (!m->field) { motor_unload(m->dll); m->dll = 0; return -1; }

    MOTOR_SYM(version,  Xpress_Version)
    MOTOR_SYM(drives,   Xpress_Drives)
    MOTOR_SYM(list,     Xpress_List)
    MOTOR_SYM(create,   Xpress_Create)
    MOTOR_SYM(targets,  Xpress_Targets)
    MOTOR_SYM(copy,     Xpress_Copy)
    MOTOR_SYM(progress, Xpress_Progress)
    MOTOR_SYM(cancel,   Xpress_Cancel)
    MOTOR_SYM(pause,    Xpress_Pause)
    MOTOR_SYM(resume,   Xpress_Resume)
    MOTOR_SYM(log,      Xpress_Log)
    MOTOR_SYM(dispose,  Xpress_Dispose)
    #undef MOTOR_SYM

    m->create(NULL, 0); /* el motor .NET se crea una sola vez al arrancar */
    return 0;
}

static void motor_close(Motor* m)
{
    if (m->dll) { m->dispose(); motor_unload(m->dll); m->dll = 0; }
}

#endif /* MOTOR_H */
