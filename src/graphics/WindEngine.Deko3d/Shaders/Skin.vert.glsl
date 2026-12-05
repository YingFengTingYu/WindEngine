#version 450 core

layout(location = 0) in vec3 position;
layout(location = 1) in vec2 texCoord;
layout(location = 2) in vec4 color;
layout(location = 3) in uvec4 joints;
layout(location = 4) in vec4 weights;
layout(location = 0) out vec2 outTexCoord;
layout(location = 1) out vec4 outColor;
layout(location = 2) out vec3 emission;

layout(std140, binding = 1) uniform MeshConstants {
    mat4 worldViewProjection;
    vec4 tint;
};
layout(std140, binding = 2) uniform MeshPalette {
    mat4 palette[256];
};

void main() {
    vec4 rest = vec4(position, 1.0);
    // System.Numerics rows occupy GLSL columns. Left matrix multiplication applies the row-vector transform.
    vec3 p = (palette[joints.x] * rest).xyz * weights.x
           + (palette[joints.y] * rest).xyz * weights.y
           + (palette[joints.z] * rest).xyz * weights.z
           + (palette[joints.w] * rest).xyz * weights.w;
    gl_Position = worldViewProjection * vec4(p, 1.0);
    gl_Position.z = 2.0 * gl_Position.z - gl_Position.w;
    outTexCoord = texCoord;
    outColor = color * tint;
    emission = vec3(0);
}
