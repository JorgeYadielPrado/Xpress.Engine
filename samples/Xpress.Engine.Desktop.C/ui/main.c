/* Xpress Copy (edición C): interfaz en C puro sobre el motor .NET (NativeAOT).
 * Barra lateral de discos, explorador de carpetas, destinos, copia con progreso,
 * pausa, cancelación y registro de eventos del motor.
 * Toolkit: Nuklear (un header) sobre SDL2. Compilación: build.bat / build.sh. */
#include <stdio.h>
#include <stdlib.h>
#include <stdint.h>
#include <string.h>

#include <SDL2/SDL.h>

#define NK_INCLUDE_FIXED_TYPES
#define NK_INCLUDE_STANDARD_IO
#define NK_INCLUDE_STANDARD_VARARGS
#define NK_INCLUDE_DEFAULT_ALLOCATOR
#define NK_INCLUDE_VERTEX_BUFFER_OUTPUT
#define NK_INCLUDE_FONT_BAKING
#define NK_INCLUDE_DEFAULT_FONT
#define NK_IMPLEMENTATION
#define NK_SDL_RENDERER_IMPLEMENTATION

/* El backend SDL de Nuklear (master) usa NK_MEMSET, que el nuklear.h actual ya
 * no define: la mapeamos a memset de <string.h>, ya incluido arriba. */
#ifndef NK_MEMSET
#define NK_MEMSET(d, c, l) memset(d, c, l)
#endif

#include "vendor/nuklear.h"
#include "vendor/nuklear_sdl_renderer.h"
#include "motor.h"

#define WINDOW_W 1080
#define WINDOW_H 660
#define BUF_SIZE (1 << 20)          /* 1 MB: respuesta JSON más grande de lo que nunca llega */
#define MAX_ENTRIES 2048
#define MAX_DRIVES 32
#define MAX_TARGETS 16
#define MAX_LOG_LINES 80
#define POLL_FRAMES 18              /* progreso/registro cada ~18 fotogramas (≈300 ms) */

/* ---------------- estado ---------------- */

typedef struct { char name[256]; int dir; long long len; int selected; } Entry;
typedef struct { char root[300]; char label[128]; long long free_b, total_b; } Drive;
typedef struct { char root[300]; long id; long long bps; } Target;

typedef struct {
    Motor motor;

    char source[1024];
    Entry entries[MAX_ENTRIES];
    int entry_count;

    Drive drives[MAX_DRIVES];
    int drive_count;

    Target targets[MAX_TARGETS];
    int target_count;

    double percent;
    int files, completed, failed, skipped, running, pending;
    long long bytes, bytes_done;
    int finished, paused, has_job;

    char log[MAX_LOG_LINES][512];
    int log_count;

    char path_edit[1024];
    char err[512];
    char status[512];
    int frame;
} App;

static App app;

/* ---------------- JSON mínimo (suficiente para lo que emite motor.dll) ---------------- */

static const char* jfind(const char* json, const char* key)
{
    char pat[80];
    snprintf(pat, sizeof pat, "\"%s\"", key);
    const char* p = strstr(json, pat);
    if (!p) return NULL;
    p = strchr(p + strlen(pat), ':');
    if (!p) return NULL;
    p++;
    while (*p == ' ') p++;
    return p;
}

static long jnum(const char* json, const char* key, long def)
{
    const char* p = jfind(json, key);
    return p ? strtol(p, NULL, 10) : def;
}

static double jdouble(const char* json, const char* key, double def)
{
    const char* p = jfind(json, key);
    return p ? strtod(p, NULL) : def;
}

static int jbool(const char* json, const char* key)
{
    const char* p = jfind(json, key);
    return p && strncmp(p, "true", 4) == 0;
}

/* Copia un string JSON (con su comilla inicial) en «out», quitando escapes. */
static void jstr(const char* p, char* out, size_t cap)
{
    size_t o = 0;
    if (!p || *p != '"') { if (cap) out[0] = 0; return; }
    p++;
    while (*p && *p != '"' && o + 1 < cap) {
        if (*p == '\\' && p[1]) {
            p++;
            if (*p == 'n') out[o++] = '\n';
            else out[o++] = *p;
            p++;
        } else out[o++] = *p++;
    }
    out[o] = 0;
}

/* Itera los strings de un array JSON: llama a cb con cada uno. */
typedef void (*StrCb)(const char* s, void* ud);
static void jarray_strings(const char* json, StrCb cb, void* ud)
{
    const char* p = json;
    while ((p = strchr(p, '"')) != NULL) {
        char item[600];
        jstr(p, item, sizeof item);
        if (item[0]) cb(item, ud);
        p = strchr(p + 1, '"');
        if (!p) break;
        p++;
    }
}

/* ---------------- registro y sondeo del motor ---------------- */

static void ui_log_line(const char* s)
{
    if (app.log_count < MAX_LOG_LINES) {
        snprintf(app.log[app.log_count++], 512, "%s", s);
    } else {
        memmove(app.log, app.log + 1, (MAX_LOG_LINES - 1) * 512);
        snprintf(app.log[MAX_LOG_LINES - 1], 512, "%s", s);
    }
}

static void log_collect(const char* s, void* ud) { (void)ud; ui_log_line(s); }

static void motor_refresh_log(void)
{
    static char buf[BUF_SIZE];
    if (app.motor.log && app.motor.log(buf, BUF_SIZE) >= 0)
        jarray_strings(buf, log_collect, NULL);
}

static void motor_refresh_progress(void)
{
    static char buf[BUF_SIZE];
    if (!app.motor.progress || app.motor.progress(buf, BUF_SIZE) < 0) return;
    if (jbool(buf, "none")) { app.has_job = 0; app.percent = 0; return; }
    app.has_job = 1;
    app.percent      = jdouble(buf, "percent", 0);
    app.files        = (int)jnum(buf, "files", 0);
    app.completed    = (int)jnum(buf, "completed", 0);
    app.failed       = (int)jnum(buf, "failed", 0);
    app.skipped      = (int)jnum(buf, "skipped", 0);
    app.running      = (int)jnum(buf, "running", 0);
    app.pending      = (int)jnum(buf, "pending", 0);
    app.bytes        = jnum(buf, "bytes", 0);
    app.bytes_done   = jnum(buf, "bytesDone", 0);
    app.finished     = jbool(buf, "finished");
    app.paused       = jbool(buf, "paused");
}

static void motor_refresh_targets(void)
{
    static char buf[BUF_SIZE];
    app.target_count = 0;
    if (!app.motor.targets || app.motor.targets(buf, BUF_SIZE) < 0) return;
    const char* p = buf;
    while (app.target_count < MAX_TARGETS && (p = strstr(p, "\"id\":")) != NULL) {
        Target* t = &app.targets[app.target_count++];
        t->id = strtol(p + 5, NULL, 10);
        const char* r = jfind(p, "root");
        jstr(r, t->root, sizeof t->root);
        t->bps = (long long)jdouble(p, "bps", 0);
        p = strchr(p, '}');
        if (!p) break;
    }
}

static void motor_refresh_drives(void)
{
    static char buf[BUF_SIZE];
    app.drive_count = 0;
    if (!app.motor.drives || app.motor.drives(buf, BUF_SIZE) < 0) return;
    const char* p = buf;
    while (app.drive_count < MAX_DRIVES && (p = strstr(p, "\"root\":")) != NULL) {
        Drive* d = &app.drives[app.drive_count++];
        jstr(p + 7, d->root, sizeof d->root);
        const char* l = jfind(p, "label");
        jstr(l, d->label, sizeof d->label);
        d->free_b = jnum(p, "free", 0);
        d->total_b = jnum(p, "total", 0);
        p = strchr(p, '}');
        if (!p) break;
    }
}

static void target_add(const char* root)
{
    if (app.target_count >= MAX_TARGETS) return;
    for (int i = 0; i < app.target_count; i++)
        if (strcmp(app.targets[i].root, root) == 0) return;
    snprintf(app.targets[app.target_count].root, 300, "%s", root);
    app.targets[app.target_count].id = 0;
    app.targets[app.target_count].bps = 0;
    app.target_count++;
}

static void drive_add_cb(const char* root, void* ud) { (void)ud; target_add(root); }

/* ---------------- explorador ---------------- */

static void browse(const char* path)
{
    static char buf[BUF_SIZE];
    app.entry_count = 0;
    if (!app.motor.list || app.motor.list(path, buf, BUF_SIZE) < 0) {
        snprintf(app.status, sizeof app.status, "No se pudo abrir: %s", path);
        return;
    }
    snprintf(app.source, sizeof app.source, "%s", path);
    snprintf(app.path_edit, sizeof app.path_edit, "%s", path);
    const char* p = buf;
    while (app.entry_count < MAX_ENTRIES && (p = strstr(p, "\"name\":")) != NULL) {
        Entry* e = &app.entries[app.entry_count];
        jstr(p + 7, e->name, sizeof e->name);
        const char* d = strstr(p, "\"dir\":");
        e->dir = d && strncmp(d + 6, "true", 4) == 0;
        const char* l = jfind(p, "len");
        e->len = l ? strtoll(l, NULL, 10) : 0;
        e->selected = 0;
        app.entry_count++;
        p = strchr(p, '}');
        if (!p) break;
    }
    app.status[0] = 0;
}

static void path_up(void)
{
    size_t n = strlen(app.source);
    while (n > 0 && app.source[n - 1] != '/' && app.source[n - 1] != '\\') n--;
    if (n > 0 && (n > 3 || app.source[0] != '/')) n--; /* conserva "C:\" y "/" */
    if (n == 0) n = 1;
    app.source[n] = 0;
    browse(app.source);
}

static void entry_path(const Entry* e, char* out, size_t cap)
{
    snprintf(out, cap, "%s", app.source);
    size_t n = strlen(out);
    if (n > 0 && out[n - 1] != '/' && out[n - 1] != '\\') {
#ifdef _WIN32
        out[n++] = '\\';
#else
        out[n++] = '/';
#endif
        out[n] = 0;
    }
    snprintf(out + n, cap - n, "%s", e->name);
}

static void select_all(int on)
{
    for (int i = 0; i < app.entry_count; i++)
        if (!app.entries[i].dir) app.entries[i].selected = on;
}

static void start_copy(void)
{
    static char dests[4096];
    size_t o = 0;
    dests[0] = 0;
    for (int i = 0; i < app.target_count && o < sizeof dests - 2; i++)
        o += (size_t)snprintf(dests + o, sizeof dests - o, "%s%s", i ? "\n" : "", app.targets[i].root);
    app.err[0] = 0;
    int r = app.motor.copy(app.source, dests, app.err, sizeof app.err);
    if (r == 0) {
        app.finished = 0;
        ui_log_line("Tirada empezada.");
        app.status[0] = 0;
    } else {
        snprintf(app.status, sizeof app.status, "No se pudo empezar: %s", app.err);
    }
}

/* ---------------- UI ---------------- */

static void draw_sidebar(struct nk_context* ctx)
{
    nk_layout_row_dynamic(ctx, 24, 1);
    if (nk_button_label(ctx, "Refrescar discos")) motor_refresh_drives();

    nk_layout_row_dynamic(ctx, 20, 1);
    nk_label(ctx, "Discos:", NK_TEXT_LEFT);
    nk_layout_row_dynamic(ctx, 190, 1);
    if (nk_group_begin(ctx, "discos", NK_WINDOW_BORDER)) {
        for (int i = 0; i < app.drive_count; i++) {
            char row[512];
            double gb = app.drives[i].free_b / 1073741824.0;
            nk_layout_row_dynamic(ctx, 22, 1);
            snprintf(row, sizeof row, "%s %s (%.0f GB libres)", app.drives[i].root, app.drives[i].label, gb);
            if (nk_button_label(ctx, row)) target_add(app.drives[i].root);
        }
        nk_group_end(ctx);
    }

    nk_layout_row_dynamic(ctx, 20, 1);
    nk_label(ctx, "Destinos:", NK_TEXT_LEFT);
    nk_layout_row_dynamic(ctx, 130, 1);
    if (nk_group_begin(ctx, "destinos", NK_WINDOW_BORDER)) {
        for (int i = 0; i < app.target_count; i++) {
            nk_layout_row_dynamic(ctx, 22, 2);
            nk_label(ctx, app.targets[i].root, NK_TEXT_LEFT);
            if (nk_button_label(ctx, "Quitar")) {
                memmove(&app.targets[i], &app.targets[i + 1],
                        (size_t)(app.target_count - i - 1) * sizeof(Target));
                app.target_count--;
                break;
            }
        }
        nk_group_end(ctx);
    }
}

static void draw_browser(struct nk_context* ctx)
{
    nk_layout_row_dynamic(ctx, 24, 4);
    if (nk_button_label(ctx, "Subir")) path_up();
    if (nk_button_label(ctx, "Refrescar")) browse(app.source);
    if (nk_button_label(ctx, "Marcar todo")) select_all(1);
    if (nk_button_label(ctx, "Limpiar")) select_all(0);

    nk_layout_row_begin(ctx, NK_DYNAMIC, 24, 4);
    nk_layout_row_push(ctx, 0.76f);
    nk_edit_string(ctx, NK_EDIT_FIELD, app.path_edit, NULL, (int)sizeof app.path_edit - 1, nk_filter_default);
    nk_layout_row_push(ctx, 0.24f);
    if (nk_button_label(ctx, "Ir")) browse(app.path_edit);
    nk_layout_row_end(ctx);

    nk_layout_row_dynamic(ctx, 22, 1);
    nk_label(ctx, app.status[0] ? app.status : "Clic en carpeta para entrar; clic en fichero para elegirlo", NK_TEXT_LEFT);

    nk_layout_row_dynamic(ctx, 380, 1);
    if (nk_group_begin(ctx, "Carpeta", NK_WINDOW_BORDER)) {
        for (int i = 0; i < app.entry_count; i++) {
            Entry* e = &app.entries[i];
            nk_layout_row_begin(ctx, NK_DYNAMIC, 22, 3);
            nk_layout_row_push(ctx, 0.55f);
            {
                char row[320];
                snprintf(row, sizeof row, "[%c] %s%s", e->selected ? 'x' : ' ', e->name, e->dir ? "/" : "");
                if (nk_button_label(ctx, row)) {
                    if (e->dir) { entry_path(e, app.path_edit, sizeof app.path_edit); browse(app.path_edit); }
                    else e->selected = !e->selected;
                }
            }
            nk_layout_row_push(ctx, 0.25f);
            if (!e->dir) {
                char mb[40];
                snprintf(mb, sizeof mb, "%.2f MB", e->len / 1048576.0);
                nk_label(ctx, mb, NK_TEXT_RIGHT);
            } else {
                nk_label(ctx, "carpeta", NK_TEXT_RIGHT);
            }
            nk_layout_row_push(ctx, 0.20f);
            if (!e->dir && nk_button_label(ctx, e->selected ? "Quitar" : "Elegir"))
                e->selected = !e->selected;
            nk_layout_row_end(ctx);
        }
        nk_group_end(ctx);
    }
}

static void draw_work(struct nk_context* ctx)
{
    nk_layout_row_dynamic(ctx, 28, 5);
    if (nk_button_label(ctx, "COPIAR")) start_copy();
    if (nk_button_label(ctx, "Pausar")) app.motor.pause();
    if (nk_button_label(ctx, "Reanudar")) app.motor.resume();
    if (nk_button_label(ctx, "Cancelar")) { app.motor.cancel(); ui_log_line("Cancelación pedida."); }
    if (nk_button_label(ctx, "Vaciar registro")) app.log_count = 0;

    nk_layout_row_dynamic(ctx, 22, 1);
    nk_prog(ctx, (nk_size)(app.percent > 100 ? 100 : app.percent), 100, 0);

    char line[512];
    snprintf(line, sizeof line, "%.1f%%   %d/%d ficheros (ok %d, fallo %d, salto %d, en marcha %d, cola %d)   %.1f/%.1f MB%s%s",
        app.percent, app.completed + app.skipped, app.files, app.completed, app.failed,
        app.skipped, app.running, app.pending,
        app.bytes_done / 1048576.0, app.bytes / 1048576.0,
        app.paused ? "   [PAUSA]" : "", app.finished ? "   [TERMINADA]" : "");
    nk_layout_row_dynamic(ctx, 18, 1);
    nk_label(ctx, line, NK_TEXT_LEFT);

    nk_layout_row_dynamic(ctx, 140, 1);
    if (nk_group_begin(ctx, "Registro del motor", NK_WINDOW_BORDER)) {
        for (int i = 0; i < app.log_count; i++) {
            nk_layout_row_dynamic(ctx, 17, 1);
            nk_label_wrap(ctx, app.log[i]);
        }
        nk_group_end(ctx);
    }
}

int main(void)
{
    if (motor_open(&app.motor) != 0) {
        fprintf(stderr, "No se encontró la DLL del motor (motor.dll / libmotor.so) junto al ejecutable.\n");
        return 1;
    }

    static char buf[BUF_SIZE];
    if (app.motor.version(buf, BUF_SIZE) >= 0) printf("Motor: %s\n", buf);
    motor_refresh_drives();

    /* Carpeta de arranque: el primer disco listo, o la carpeta personal. */
    const char* start = app.drive_count > 0 ? app.drives[0].root : getenv("HOME");
    if (!start) start = ".";
    snprintf(app.path_edit, sizeof app.path_edit, "%s", start);
    browse(start);

    SDL_SetHint(SDL_HINT_VIDEO_HIGHDPI_DISABLED, "0");
    if (SDL_Init(SDL_INIT_VIDEO) != 0) { SDL_Log("SDL_Init: %s", SDL_GetError()); return 1; }
    SDL_Window* win = SDL_CreateWindow("Xpress Copy (C + motor .NET nativo)",
        SDL_WINDOWPOS_CENTERED, SDL_WINDOWPOS_CENTERED,
        WINDOW_W, WINDOW_H, SDL_WINDOW_SHOWN | SDL_WINDOW_ALLOW_HIGHDPI | SDL_WINDOW_RESIZABLE);
    if (!win) { SDL_Log("SDL_CreateWindow: %s", SDL_GetError()); return 1; }
    SDL_Renderer* ren = SDL_CreateRenderer(win, -1, SDL_RENDERER_ACCELERATED | SDL_RENDERER_PRESENTVSYNC);
    if (!ren) { SDL_Log("SDL_CreateRenderer: %s", SDL_GetError()); return 1; }

    float font_scale = 1.0f;
    {
        int rw, rh, ww, wh;
        SDL_GetRendererOutputSize(ren, &rw, &rh);
        SDL_GetWindowSize(win, &ww, &wh);
        float sx = (float)rw / (float)ww, sy = (float)rh / (float)wh;
        SDL_RenderSetScale(ren, sx, sy);
        font_scale = sy;
    }

    struct nk_context* ctx = nk_sdl_init(win, ren);
    {
        struct nk_font_atlas* atlas;
        struct nk_font_config cfg = nk_font_config(0);
        struct nk_font* font;
        nk_sdl_font_stash_begin(&atlas);
        font = nk_font_atlas_add_default(atlas, 14.0f * font_scale, &cfg);
        nk_sdl_font_stash_end();
        if (font) { font->handle.height /= font_scale; nk_style_set_font(ctx, &font->handle); }
    }

    int running = 1;
    while (running) {
        SDL_Event evt;
        nk_input_begin(ctx);
        while (SDL_PollEvent(&evt)) {
            if (evt.type == SDL_QUIT) running = 0;
            nk_sdl_handle_event(&evt);
        }
        nk_sdl_handle_grab();
        nk_input_end(ctx);

        if (++app.frame % POLL_FRAMES == 0) {
            motor_refresh_progress();
            motor_refresh_targets();
            motor_refresh_log();
        }

        int ww = WINDOW_W, wh = WINDOW_H;
        SDL_GetWindowSize(win, &ww, &wh);
        if (nk_begin(ctx, "Xpress Copy", nk_rect(0, 0, (float)ww, (float)wh),
            NK_WINDOW_BORDER | NK_WINDOW_TITLE | NK_WINDOW_NO_SCROLLBAR))
        {
            nk_layout_row_dynamic(ctx, 380, 4);
            nk_layout_row_push(ctx, 0.22f);
            if (nk_group_begin(ctx, "lateral", NK_WINDOW_BORDER | NK_WINDOW_TITLE)) {
                draw_sidebar(ctx);
                nk_group_end(ctx);
            }
            nk_layout_row_push(ctx, 0.78f);
            if (nk_group_begin(ctx, "principal", NK_WINDOW_NO_SCROLLBAR)) {
                draw_browser(ctx);
                nk_group_end(ctx);
            }
            nk_layout_row_end(ctx);
            draw_work(ctx);
        }
        nk_end(ctx);

        nk_sdl_render(NK_ANTI_ALIASING_ON);
    }

    nk_sdl_shutdown();
    SDL_DestroyRenderer(ren);
    SDL_DestroyWindow(win);
    SDL_Quit();
    motor_close(&app.motor);
    return 0;
}
