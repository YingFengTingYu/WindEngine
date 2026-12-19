#include <switch.h>
#include <EGL/egl.h>
#include <GL/glcorearb.h>
#include <string.h>
#include <stdio.h>

static void log_size(const char *stage, EGLDisplay d, EGLSurface s, unsigned color)
{
    EGLint w = -1, h = -1;
    eglQuerySurface(d, s, EGL_WIDTH, &w);
    eglQuerySurface(d, s, EGL_HEIGHT, &h);
    char line[192];
    int len = snprintf(line, sizeof(line), "[NATIVE-EGL] %s size=%dx%d pixel=%08x egl=%x\n", stage, w, h, color, eglGetError());
    svcOutputDebugString(line, len);
}

int main(void)
{
    int w = 1920, h = 1080;
    NWindow *window = nwindowGetDefault();
    if (R_FAILED(nwindowSetDimensions(window, w, h))) return 1;
    EGLDisplay d = eglGetDisplay(EGL_DEFAULT_DISPLAY);
    if (!eglInitialize(d, NULL, NULL) || !eglBindAPI(EGL_OPENGL_API)) return 2;
    EGLint attrs[] = {EGL_SURFACE_TYPE, EGL_WINDOW_BIT, EGL_RENDERABLE_TYPE, EGL_OPENGL_BIT, EGL_RED_SIZE, 8, EGL_GREEN_SIZE, 8, EGL_BLUE_SIZE, 8, EGL_ALPHA_SIZE, 8, EGL_DEPTH_SIZE, 24, EGL_STENCIL_SIZE, 0, EGL_NONE};
    EGLConfig config;
    EGLint count;
    if (!eglChooseConfig(d, attrs, &config, 1, &count) || count != 1) return 3;
    EGLSurface s = eglCreateWindowSurface(d, config, window, NULL);
    EGLint version[] = {EGL_CONTEXT_OPENGL_PROFILE_MASK, EGL_CONTEXT_OPENGL_CORE_PROFILE_BIT, EGL_CONTEXT_MAJOR_VERSION, 4, EGL_CONTEXT_MINOR_VERSION, 3, EGL_NONE};
    EGLContext ctx = eglCreateContext(d, config, EGL_NO_CONTEXT, version);
    if (!ctx || !eglMakeCurrent(d, s, s, ctx) || !eglSwapInterval(d, 1)) return 4;
    log_size("created", d, s, 0);
    void (*viewport)(int,int,int,int) = (void*)eglGetProcAddress("glViewport");
    void (*color)(float,float,float,float) = (void*)eglGetProcAddress("glClearColor");
    void (*clear)(unsigned) = (void*)eglGetProcAddress("glClear");
    void (*read)(int,int,int,int,unsigned,unsigned,void*) = (void*)eglGetProcAddress("glReadPixels");
    if (!viewport || !color || !clear || !read) return 6;
    viewport(0, 0, w, h);
    color(1, 0, 0, 1);
    clear(GL_COLOR_BUFFER_BIT);
#ifdef DRAW_TRIANGLE
    #define PROC(type, name) type name = (type)eglGetProcAddress(#name); if (!name) return 7
    PROC(PFNGLCREATESHADERPROC,glCreateShader);
    PROC(PFNGLSHADERSOURCEPROC,glShaderSource);
    PROC(PFNGLCOMPILESHADERPROC,glCompileShader);
    PROC(PFNGLCREATEPROGRAMPROC,glCreateProgram);
    PROC(PFNGLATTACHSHADERPROC,glAttachShader);
    PROC(PFNGLLINKPROGRAMPROC,glLinkProgram);
    PROC(PFNGLUSEPROGRAMPROC,glUseProgram);
    PROC(PFNGLGENVERTEXARRAYSPROC,glGenVertexArrays);
    PROC(PFNGLBINDVERTEXARRAYPROC,glBindVertexArray);
    PROC(PFNGLDRAWARRAYSPROC,glDrawArrays);
    const char *vert = "#version 330 core\nvoid main(){gl_Position=vec4(gl_VertexID==1?3:-1,gl_VertexID==2?3:-1,0,1);}";
    const char *frag = "#version 330 core\nout vec4 color; void main(){color=vec4(0,1,0,1);}";
    unsigned vs=glCreateShader(GL_VERTEX_SHADER), fs=glCreateShader(GL_FRAGMENT_SHADER), p=glCreateProgram();
    glShaderSource(vs,1,&vert,NULL); glCompileShader(vs); glAttachShader(p,vs);
    glShaderSource(fs,1,&frag,NULL); glCompileShader(fs); glAttachShader(p,fs);
    glLinkProgram(p); glUseProgram(p);
    unsigned vao;
    glGenVertexArrays(1,&vao); glBindVertexArray(vao);
    glDrawArrays(GL_TRIANGLES,0,3);
    const unsigned expected = 0xff00ff00;
#else
    const unsigned expected = 0xff0000ff;
#endif
    unsigned pixel = 0;
    read(w-1, h-1, 1, 1, GL_RGBA, GL_UNSIGNED_BYTE, &pixel);
    log_size("drawn", d, s, pixel);
    if (!eglSwapBuffers(d,s)) return 5;
    log_size("swapped", d, s, pixel);
    eglMakeCurrent(d, EGL_NO_SURFACE, EGL_NO_SURFACE, EGL_NO_CONTEXT);
    eglDestroyContext(d, ctx);
    eglDestroySurface(d,s);
    eglTerminate(d);
    if (pixel != expected) return 8;
    const char *pass = "[NATIVE-EGL] PASS\n";
    svcOutputDebugString(pass, strlen(pass));
    return 0;
}
