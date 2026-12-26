#ifndef ECHOSOUND_TRENCH_LIGHT
#define ECHOSOUND_TRENCH_LIGHT

// Intersect the actual planes of silt behind the wreck. Sampling at fixed
// radial distance would wrap a straight shaft around the viewer at wide FOV.
float Shaft(float3 eye, float3 direction, float farDepth, float z, float phase)
{
    float along = (eye.z-z)/max(.001,-direction.z);
    float3 p = eye + direction*along;
    float height = smoothstep(-18,34,p.y);
    float x = p.x+.34*p.y-2.6+phase;
    float a = x+.31*sin(.14*_Time.y+phase);
    float streak = .64+.15*sin(.84*a+phase)+.097*cos(2.63*a-.079*_Time.y)
                       +.057*cos(4.62*a+phase*1.52);
    float band = exp(-.028*x*x)+.36*exp(-.189*(x-8.4)*(x-8.4));
    float path = smoothstep(-6,13,farDepth-along)*smoothstep(.19,.62,-direction.z);
    return streak*band*height*path;
}

float3 TrenchLight(float3 direction, float farDepth)
{
    float3 eye = ObjSpaceViewDir(float4(0,0,0,1));
    float shafts = .25*Shaft(eye,direction,farDepth,-37,1.81)
                 + .51*Shaft(eye,direction,farDepth,-49,-.41)
                 + .24*Shaft(eye,direction,farDepth,-64,-3.6);
    float3 offset = float3(-.236,20.7,-49.915)-eye;
    float along = dot(offset,direction);
    float distance = length(offset - along*direction);
    float flash = pow(.5+.5*cos(_Time.y*1.52),11);
    float3 beacon = float3(1,.213,.071)*exp(-distance*1.97)*flash*smoothstep(-1.6,0,farDepth-along);
    // Service lamps illuminate the silt over the near slope on either side.
    float3 lamp = float3(sign(direction.x)*18.2,6.65+sign(direction.x)*1.78,-20.56);
    float3 delta = lamp-eye;
    float depth = clamp(dot(delta.xz,direction.xz)/max(.001,dot(direction.xz,direction.xz)),0,farDepth);
    float3 local = direction*depth-delta;
    float h = max(0,-local.y);
    float width = .77+h*.24;
    float cone = exp(-dot(local.xz,local.xz)/(width*width))*exp(-h*.112)*smoothstep(-.4,.61,-local.y);
    return float3(.231,.418,.46)*shafts + beacon*.394 + float3(.117,.173,.166)*cone;
}
#endif
