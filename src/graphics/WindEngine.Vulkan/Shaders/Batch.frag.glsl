#version 450
layout(set = 0, binding = 0) uniform sampler2D sourceTexture;
layout(push_constant) uniform BatchConstants
{
    int useTexture;
}
pushConstants;
layout(location = 0) in vec2 inTexCoord;
layout(location = 1) in vec4 inColor;
layout(location = 0) out vec4 outColor;
void main()
{
    outColor = pushConstants.useTexture != 0 ? texture(sourceTexture, inTexCoord) * inColor : inColor;
}
