#ifndef OPENCITIES_WINDOWS
#define OPENCITIES_WINDOWS
// How much of a pixel is window, from 0 to 1. One unit is a window across and a floor up.
// The edges are as soft as the pixel is wide, so far walls fade to an even tone and never flicker.
float PaneSide(float at, float low, float high)
{
    float wide = max(fwidth(at), 1e-4), from = at - wide * 0.5, to = at + wide * 0.5;
    float a = floor(from) * (high - low) + clamp(frac(from), low, high) - low;
    float b = floor(to) * (high - low) + clamp(frac(to), low, high) - low;
    return saturate((b - a) / wide);
}
float Pane(float2 uv) { return PaneSide(uv.x, 0.24, 0.76) * PaneSide(uv.y, 0.28, 0.8); }
#endif
