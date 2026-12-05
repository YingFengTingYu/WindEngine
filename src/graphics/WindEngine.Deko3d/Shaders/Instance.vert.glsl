#version 450 core
layout(location = 0) in vec3 position;
layout(location = 1) in vec2 texCoord;
layout(location = 2) in vec4 color;
layout(location = 3) in vec3 additive;
layout(location = 0) out vec2 outTexCoord;
layout(location = 1) out vec4 outColor;
layout(location = 2) out vec3 emission;
layout(std140, binding = 1) uniform MeshConstants { mat4 viewProjection; vec4 tint; };
layout(std140, binding = 2) uniform MeshInstances { mat4 worlds[256]; };

void main() {
    gl_Position = viewProjection * worlds[gl_InstanceID] * vec4(position, 1.0);
    gl_Position.z = 2.0 * gl_Position.z - gl_Position.w;
    outTexCoord = texCoord;
    bool prepared = tint.a <= -1.0;
    outColor = color * vec4(tint.rgb, prepared ? -1.0 - tint.a : tint.a);
    emission = prepared ? additive : vec3(0);
}
