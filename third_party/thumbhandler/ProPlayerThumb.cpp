#include <windows.h>
#include <objbase.h>
#include <propsys.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <thumbcache.h>
#include <wincodec.h>

#include <algorithm>
#include <atomic>
#include <cerrno>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <string>
#include <vector>

#include "ffshim.h"

namespace {

// {7E4B2A91-6C3D-4F18-9A52-D81F0C3E4B72}
// Keep this CLSID synchronized with the installer (.iss) and install-local.ps1.
static const CLSID CLSID_ProPlayerThumb = {
    0x7e4b2a91, 0x6c3d, 0x4f18,
    { 0x9a, 0x52, 0xd8, 0x1f, 0x0c, 0x3e, 0x4b, 0x72 }
};

constexpr wchar_t kClsidString[]        = L"{7E4B2A91-6C3D-4F18-9A52-D81F0C3E4B72}";
constexpr wchar_t kThumbProviderIid[]   = L"{e357fccd-a995-4576-b01f-234630154e96}";
constexpr wchar_t kFriendlyName[]       = L"ProPlayer Thumbnail Provider";

constexpr uint64_t kMaxRawScanBytes          = 64ULL * 1024 * 1024;
constexpr uint32_t kMaxEmbeddedJpegBytes     = 32U * 1024 * 1024;
constexpr uint32_t kMinThumbEmbeddedJpeg     = 4U * 1024;
constexpr int      kMaxJpegSegments          = 256;
constexpr DWORD    kScanChunkBytes           = 256U * 1024;
constexpr UINT     kMaxThumbnailDimension    = 2048U;

enum class MediaKind {
    Unknown,
    Audio,
    RawImage,
    StandardImage,
    Video,
};

constexpr const wchar_t* kAudioExtensions[] = {
    L".flac", L".mp3", L".wav", L".ogg", L".opus", L".m4a",
    L".aac", L".alac", L".aiff", L".wma", L".ape", L".wv",
};

constexpr const wchar_t* kRawExtensions[] = {
    L".cr2", L".cr3", L".nef", L".nrw", L".arw", L".srf", L".sr2",
    L".dng", L".orf", L".rw2", L".raf", L".pef", L".srw", L".3fr",
    L".iiq", L".rwl", L".erf", L".mrw", L".dcr", L".kdc", L".x3f",
};

constexpr const wchar_t* kStandardImageExtensions[] = {
    L".webp", L".avif", L".jxl", L".heic", L".heif",
    L".png", L".jpg", L".jpeg", L".tif", L".tiff",
};

constexpr const wchar_t* kVideoExtensions[] = {
    L".mov", L".mp4", L".mkv", L".mxf", L".avi", L".webm", L".ts",
    L".m2ts", L".flv", L".wmv", L".r3d", L".exr", L".dpx", L".y4m",
};

HMODULE            g_hModule = nullptr;
std::atomic<long>  g_dllRefCount{ 0 };

// Minimal COM smart pointer to avoid external dependencies (ATL/WRL).
template <typename T>
class ComPtr {
public:
    ComPtr() = default;
    ~ComPtr() { Reset(); }
    ComPtr(const ComPtr&) = delete;
    ComPtr& operator=(const ComPtr&) = delete;
    ComPtr(ComPtr&& other) noexcept : m_ptr(other.m_ptr) { other.m_ptr = nullptr; }
    ComPtr& operator=(ComPtr&& other) noexcept {
        if (this != &other) {
            Reset();
            m_ptr = other.m_ptr;
            other.m_ptr = nullptr;
        }
        return *this;
    }

    void Reset(T* ptr = nullptr) {
        if (m_ptr) {
            m_ptr->Release();
        }
        m_ptr = ptr;
    }

    T* Get() const { return m_ptr; }
    T* operator->() const { return m_ptr; }
    explicit operator bool() const { return m_ptr != nullptr; }

    T** ReleaseAndGetAddressOf() {
        Reset();
        return &m_ptr;
    }

    T* Detach() {
        T* p = m_ptr;
        m_ptr = nullptr;
        return p;
    }

private:
    T* m_ptr = nullptr;
};

template <size_t N>
bool ContainsExt(const wchar_t* const (&table)[N], const wchar_t* ext) {
    for (size_t i = 0; i < N; ++i) {
        if (_wcsicmp(table[i], ext) == 0) {
            return true;
        }
    }
    return false;
}

const wchar_t* GetFileExtension(const std::wstring& path) {
    const wchar_t* s = path.c_str();
    const wchar_t* lastDot = nullptr;
    for (const wchar_t* p = s; *p != L'\0'; ++p) {
        if (*p == L'\\' || *p == L'/') {
            lastDot = nullptr;
        } else if (*p == L'.') {
            lastDot = p;
        }
    }
    return lastDot ? lastDot : L"";
}

MediaKind ClassifyExtension(const wchar_t* ext) {
    if (!ext || ext[0] == L'\0') return MediaKind::Unknown;
    if (ContainsExt(kAudioExtensions, ext)) return MediaKind::Audio;
    if (ContainsExt(kRawExtensions, ext)) return MediaKind::RawImage;
    if (ContainsExt(kStandardImageExtensions, ext)) return MediaKind::StandardImage;
    if (ContainsExt(kVideoExtensions, ext)) return MediaKind::Video;
    return MediaKind::Unknown;
}

void ComputeFitSize(UINT srcW, UINT srcH, UINT maxDim, UINT& dstW, UINT& dstH) {
    if (srcW == 0 || srcH == 0 || maxDim == 0) {
        dstW = dstH = 0;
        return;
    }
    const UINT largest = std::max(srcW, srcH);
    if (largest <= maxDim) {
        dstW = srcW;
        dstH = srcH;
        return;
    }
    const double scale = static_cast<double>(maxDim) / static_cast<double>(largest);
    dstW = std::max<UINT>(1U, static_cast<UINT>(std::lround(static_cast<double>(srcW) * scale)));
    dstH = std::max<UINT>(1U, static_cast<UINT>(std::lround(static_cast<double>(srcH) * scale)));
}

HBITMAP CreateTopDownBgraBitmap(UINT width, UINT height, uint8_t** outBits) {
    if (width == 0 || height == 0 || !outBits) return nullptr;
    BITMAPINFO bmi{};
    bmi.bmiHeader.biSize        = sizeof(BITMAPINFOHEADER);
    bmi.bmiHeader.biWidth       = static_cast<LONG>(width);
    bmi.bmiHeader.biHeight      = -static_cast<LONG>(height); // top-down
    bmi.bmiHeader.biPlanes      = 1;
    bmi.bmiHeader.biBitCount    = 32;
    bmi.bmiHeader.biCompression = BI_RGB;

    void* bits = nullptr;
    HBITMAP hbmp = CreateDIBSection(nullptr, &bmi, DIB_RGB_COLORS, &bits, nullptr, 0);
    if (!hbmp || !bits) {
        if (hbmp) DeleteObject(hbmp);
        return nullptr;
    }
    *outBits = static_cast<uint8_t*>(bits);
    return hbmp;
}

bool HasTransparency(const uint8_t* bgra, size_t pixelCount) {
    for (size_t i = 0; i < pixelCount; ++i) {
        if (bgra[i * 4 + 3] != 255) {
            return true;
        }
    }
    return false;
}

std::wstring GetModuleDirectory() {
    std::wstring buf(MAX_PATH, L'\0');
    for (;;) {
        DWORD len = GetModuleFileNameW(g_hModule, buf.data(), static_cast<DWORD>(buf.size()));
        if (len == 0) return L"";
        if (len < buf.size() - 1) {
            buf.resize(len);
            break;
        }
        if (buf.size() >= 32768) return L"";
        buf.resize(buf.size() * 2);
    }
    const size_t slash = buf.find_last_of(L"\\/");
    return (slash == std::wstring::npos) ? L"" : buf.substr(0, slash);
}

std::wstring GetModuleFullPath() {
    std::wstring buf(MAX_PATH, L'\0');
    for (;;) {
        DWORD len = GetModuleFileNameW(g_hModule, buf.data(), static_cast<DWORD>(buf.size()));
        if (len == 0) return L"";
        if (len < buf.size() - 1) {
            buf.resize(len);
            return buf;
        }
        if (buf.size() >= 32768) return L"";
        buf.resize(buf.size() * 2);
    }
}

// ---------------------------------------------------------------------------
// Audio tile renderer: dark rounded glass card (#14161E) with subtle #26FFFFFF
// 1px border and crisp anti-aliased SDF beamed eighth-note (#EDF0F5).
// ---------------------------------------------------------------------------

float Clamp01(float v) {
    return std::max(0.0f, std::min(1.0f, v));
}

float SdRoundBox(float px, float py, float hx, float hy, float r) {
    const float qx = std::fabs(px) - (hx - r);
    const float qy = std::fabs(py) - (hy - r);
    const float ox = std::max(qx, 0.0f);
    const float oy = std::max(qy, 0.0f);
    return std::sqrt(ox * ox + oy * oy) + std::min(std::max(qx, qy), 0.0f) - r;
}

float SdSegment(float px, float py, float ax, float ay, float bx, float by) {
    const float pax = px - ax;
    const float pay = py - ay;
    const float bax = bx - ax;
    const float bay = by - ay;
    const float denom = bax * bax + bay * bay;
    const float h = (denom > 1e-8f) ? Clamp01((pax * bax + pay * bay) / denom) : 0.0f;
    const float dx = pax - bax * h;
    const float dy = pay - bay * h;
    return std::sqrt(dx * dx + dy * dy);
}

// First-order Newton distance to a rotated ellipse centered at (cx, cy).
float SdRotatedEllipse(float px, float py, float cx, float cy, float rx, float ry, float cosA, float sinA) {
    const float tx = px - cx;
    const float ty = py - cy;
    const float lx =  tx * cosA + ty * sinA;
    const float ly = -tx * sinA + ty * cosA;
    const float invRx2 = 1.0f / (rx * rx);
    const float invRy2 = 1.0f / (ry * ry);
    const float f = lx * lx * invRx2 + ly * ly * invRy2 - 1.0f;
    const float gx = 2.0f * lx * invRx2;
    const float gy = 2.0f * ly * invRy2;
    const float gLen = std::sqrt(gx * gx + gy * gy);
    if (gLen < 1e-6f) {
        return -std::min(rx, ry);
    }
    return f / gLen;
}

// Exact signed distance to a closed polygon (negative inside, positive outside).
float SdPolygon(float px, float py, const float* vx, const float* vy, int count) {
    float d2 = 1e20f;
    float s = 1.0f;
    for (int i = 0, j = count - 1; i < count; j = i, ++i) {
        const float ex = vx[j] - vx[i];
        const float ey = vy[j] - vy[i];
        const float wx = px - vx[i];
        const float wy = py - vy[i];
        const float denom = ex * ex + ey * ey;
        const float t = (denom > 1e-8f) ? Clamp01((wx * ex + wy * ey) / denom) : 0.0f;
        const float bx = wx - ex * t;
        const float by = wy - ey * t;
        d2 = std::min(d2, bx * bx + by * by);

        const bool c1 = py >= vy[i];
        const bool c2 = py < vy[j];
        const bool c3 = ex * wy > ey * wx;
        if ((c1 && c2 && c3) || (!c1 && !c2 && !c3)) {
            s = -s;
        }
    }
    return s * std::sqrt(d2);
}

void EvalCubicBezier(
    float x0, float y0, float x1, float y1, float x2, float y2, float x3, float y3,
    float t, float& ox, float& oy)
{
    const float u = 1.0f - t;
    const float u2 = u * u;
    const float t2 = t * t;
    const float w0 = u2 * u;
    const float w1 = 3.0f * u2 * t;
    const float w2 = 3.0f * u * t2;
    const float w3 = t2 * t;
    ox = w0 * x0 + w1 * x1 + w2 * x2 + w3 * x3;
    oy = w0 * y0 + w1 * y1 + w2 * y2 + w3 * y3;
}

uint8_t ToByte(float v) {
    const int iv = static_cast<int>(std::lround(Clamp01(v) * 255.0f));
    return static_cast<uint8_t>(std::max(0, std::min(255, iv)));
}

HRESULT RenderAudioTile(UINT cx, HBITMAP* phbmp, WTS_ALPHATYPE* pdwAlpha) {
    uint8_t* bits = nullptr;
    HBITMAP hbmp = CreateTopDownBgraBitmap(cx, cx, &bits);
    if (!hbmp) return E_OUTOFMEMORY;

    const float size    = static_cast<float>(cx);
    const float center  = size * 0.5f;
    const float pad     = (cx >= 32) ? std::max(1.0f, size * 0.03125f) : 0.0f;
    const float half    = std::max(1.0f, center - pad);
    const float tileR   = half * 0.45f;
    const float borderW = (cx >= 128) ? 1.25f : 1.0f;

    // Design-space scale (256-unit grid matching icons/file_audio.ico).
    const float scale = size / 256.0f;
    const float invScale = 1.0f / scale;

    // Notehead tilted -20 deg centered at (102, 174), semi-axes (30, 21).
    const float cosA = 0.93969262f;
    const float sinA = -0.34202014f;

    // Stem: rounded vertical capsule from (124, 66) to (124, 162), half-width >= 8 design units.
    const float stemHalfW = std::max(8.0f, 0.85f * invScale);

    // Precompute closed polygon for the graceful curved single eighth-note flag.
    constexpr int kSegs = 12;
    constexpr int kFlagPts = kSegs * 4;
    float flagX[kFlagPts];
    float flagY[kFlagPts];
    int n = 0;
    for (int i = 0; i < kSegs; ++i) {
        const float t = static_cast<float>(i) / static_cast<float>(kSegs);
        EvalCubicBezier(124.0f, 58.0f, 132.0f, 82.0f, 190.0f, 84.0f, 180.0f, 134.0f, t, flagX[n], flagY[n]);
        ++n;
    }
    for (int i = 0; i < kSegs; ++i) {
        const float t = static_cast<float>(i) / static_cast<float>(kSegs);
        EvalCubicBezier(180.0f, 134.0f, 176.0f, 149.0f, 169.0f, 158.0f, 161.0f, 163.0f, t, flagX[n], flagY[n]);
        ++n;
    }
    for (int i = 0; i < kSegs; ++i) {
        const float t = static_cast<float>(i) / static_cast<float>(kSegs);
        EvalCubicBezier(161.0f, 163.0f, 166.0f, 143.0f, 165.0f, 122.0f, 153.0f, 108.0f, t, flagX[n], flagY[n]);
        ++n;
    }
    for (int i = 0; i < kSegs; ++i) {
        const float t = static_cast<float>(i) / static_cast<float>(kSegs);
        EvalCubicBezier(153.0f, 108.0f, 145.0f, 99.0f, 136.0f, 95.0f, 124.0f, 93.0f, t, flagX[n], flagY[n]);
        ++n;
    }

    // Dark tile gradient (#181B24 -> #0C0E13), subtle #18FFFFFF border, #F4F6FA single eighth note.
    const float borderBaseA = static_cast<float>(0x18) / 255.0f;
    constexpr float kNoteR = 244.0f / 255.0f;
    constexpr float kNoteG = 246.0f / 255.0f;
    constexpr float kNoteB = 250.0f / 255.0f;

    for (UINT y = 0; y < cx; ++y) {
        const float dy = (static_cast<float>(y) + 0.5f) - center;
        const float gy = (static_cast<float>(y) + 0.5f) * invScale;
        const float vGrad = Clamp01((dy + half) / (2.0f * half));
        const float bgR = (24.0f + (12.0f - 24.0f) * vGrad) / 255.0f;
        const float bgG = (27.0f + (14.0f - 27.0f) * vGrad) / 255.0f;
        const float bgB = (36.0f + (19.0f - 36.0f) * vGrad) / 255.0f;

        uint8_t* row = bits + static_cast<size_t>(y) * cx * 4;
        for (UINT x = 0; x < cx; ++x) {
            const float dx = (static_cast<float>(x) + 0.5f) - center;
            const float dTile = SdRoundBox(dx, dy, half, half, tileR);
            const float tileCov = Clamp01(0.5f - dTile);
            if (tileCov <= 0.0f) {
                row[x * 4 + 0] = 0;
                row[x * 4 + 1] = 0;
                row[x * 4 + 2] = 0;
                row[x * 4 + 3] = 0;
                continue;
            }

            // Premultiplied tile fill.
            float outR = bgR * tileCov;
            float outG = bgG * tileCov;
            float outB = bgB * tileCov;
            float outA = tileCov;

            // Very subtle inner 1px border (#18FFFFFF).
            const float innerCov = Clamp01(0.5f - (dTile + borderW));
            const float borderCov = std::max(0.0f, tileCov - innerCov);
            if (borderCov > 0.0f) {
                const float ba = borderBaseA * borderCov;
                const float invBa = 1.0f - ba;
                outR = ba + outR * invBa;
                outG = ba + outG * invBa;
                outB = ba + outB * invBa;
                outA = ba + outA * invBa;
            }

            // Single eighth-note SDF (notehead + vertical stem + curved flag).
            const float gx = (static_cast<float>(x) + 0.5f) * invScale;
            const float dHead = SdRotatedEllipse(gx, gy, 102.0f, 174.0f, 30.0f, 21.0f, cosA, sinA);
            const float dStem = SdSegment(gx, gy, 124.0f, 162.0f, 124.0f, 66.0f) - stemHalfW;
            const float dFlag = SdPolygon(gx, gy, flagX, flagY, kFlagPts);

            const float dNotePx = std::min({ dHead, dStem, dFlag }) * scale;
            const float noteCov = Clamp01(0.5f - dNotePx) * tileCov;
            if (noteCov > 0.0f) {
                const float invNa = 1.0f - noteCov;
                outR = kNoteR * noteCov + outR * invNa;
                outG = kNoteG * noteCov + outG * invNa;
                outB = kNoteB * noteCov + outB * invNa;
                outA = noteCov + outA * invNa;
            }

            row[x * 4 + 0] = ToByte(outB);
            row[x * 4 + 1] = ToByte(outG);
            row[x * 4 + 2] = ToByte(outR);
            row[x * 4 + 3] = ToByte(outA);
        }
    }

    *phbmp = hbmp;
    *pdwAlpha = WTSAT_ARGB;
    return S_OK;
}

// ---------------------------------------------------------------------------
// WIC decoding (with EXIF orientation + high-speed downscaling)
// ---------------------------------------------------------------------------

WICBitmapTransformOptions ReadExifOrientation(IWICBitmapFrameDecode* frame) {
    ComPtr<IWICMetadataQueryReader> reader;
    if (FAILED(frame->GetMetadataQueryReader(reader.ReleaseAndGetAddressOf())) || !reader) {
        return WICBitmapTransformRotate0;
    }

    static constexpr const wchar_t* kQueries[] = {
        L"/app1/ifd/{ushort=274}",
        L"/ifd/{ushort=274}",
    };

    for (const wchar_t* q : kQueries) {
        PROPVARIANT val;
        PropVariantInit(&val);
        const HRESULT hr = reader->GetMetadataByName(q, &val);
        USHORT orientation = 1;
        bool ok = false;
        if (SUCCEEDED(hr)) {
            if (val.vt == VT_UI2) {
                orientation = val.uiVal;
                ok = true;
            } else if (val.vt == VT_UI1) {
                orientation = val.bVal;
                ok = true;
            } else if (val.vt == VT_UI4) {
                orientation = static_cast<USHORT>(val.ulVal);
                ok = true;
            }
        }
        PropVariantClear(&val);
        if (ok) {
            switch (orientation) {
            case 2: return WICBitmapTransformFlipHorizontal;
            case 3: return WICBitmapTransformRotate180;
            case 4: return WICBitmapTransformFlipVertical;
            case 5: return static_cast<WICBitmapTransformOptions>(WICBitmapTransformRotate90 | WICBitmapTransformFlipHorizontal);
            case 6: return WICBitmapTransformRotate90;
            case 7: return static_cast<WICBitmapTransformOptions>(WICBitmapTransformRotate270 | WICBitmapTransformFlipHorizontal);
            case 8: return WICBitmapTransformRotate270;
            default: return WICBitmapTransformRotate0;
            }
        }
    }
    return WICBitmapTransformRotate0;
}

HRESULT DecodeWicFromDecoder(
    IWICImagingFactory* factory,
    IWICBitmapDecoder* decoder,
    UINT cx,
    HBITMAP* phbmp,
    WTS_ALPHATYPE* pdwAlpha)
{
    ComPtr<IWICBitmapFrameDecode> frame;
    HRESULT hr = decoder->GetFrame(0, frame.ReleaseAndGetAddressOf());
    if (FAILED(hr) || !frame) return FAILED(hr) ? hr : E_FAIL;

    UINT srcW = 0, srcH = 0;
    hr = frame->GetSize(&srcW, &srcH);
    if (FAILED(hr) || srcW == 0 || srcH == 0) return E_FAIL;

    UINT dstW = 0, dstH = 0;
    ComputeFitSize(srcW, srcH, cx, dstW, dstH);
    if (dstW == 0 || dstH == 0) return E_FAIL;

    const WICBitmapTransformOptions orient = ReadExifOrientation(frame.Get());
    ComPtr<IWICBitmapSource> source;
    if (dstW < srcW || dstH < srcH) {
        ComPtr<IWICBitmapScaler> scaler;
        hr = factory->CreateBitmapScaler(scaler.ReleaseAndGetAddressOf());
        if (SUCCEEDED(hr) && scaler) {
            hr = scaler->Initialize(frame.Get(), dstW, dstH, WICBitmapInterpolationModeFant);
            if (SUCCEEDED(hr)) {
                source.Reset(scaler.Detach());
            }
        }
    }
    if (!source) {
        frame->AddRef();
        source.Reset(frame.Get());
    }

    ComPtr<IWICFormatConverter> converter;
    hr = factory->CreateFormatConverter(converter.ReleaseAndGetAddressOf());
    if (FAILED(hr) || !converter) return E_FAIL;

    hr = converter->Initialize(
        source.Get(),
        GUID_WICPixelFormat32bppPBGRA,
        WICBitmapDitherTypeNone,
        nullptr,
        0.0,
        WICBitmapPaletteTypeCustom);
    if (FAILED(hr)) return hr;

    ComPtr<IWICBitmapSource> finalSource;
    if (orient != WICBitmapTransformRotate0) {
        ComPtr<IWICBitmapFlipRotator> rotator;
        if (SUCCEEDED(factory->CreateBitmapFlipRotator(rotator.ReleaseAndGetAddressOf())) && rotator) {
            if (SUCCEEDED(rotator->Initialize(converter.Get(), orient))) {
                finalSource.Reset(rotator.Detach());
            }
        }
    }
    if (!finalSource) {
        converter->AddRef();
        finalSource.Reset(converter.Get());
    }

    UINT outW = 0, outH = 0;
    hr = finalSource->GetSize(&outW, &outH);
    if (FAILED(hr) || outW == 0 || outH == 0) return E_FAIL;
    if (outW > cx || outH > cx) {
        UINT fitW = 0, fitH = 0;
        ComputeFitSize(outW, outH, cx, fitW, fitH);
        ComPtr<IWICBitmapScaler> clampScaler;
        if (SUCCEEDED(factory->CreateBitmapScaler(clampScaler.ReleaseAndGetAddressOf())) && clampScaler &&
            SUCCEEDED(clampScaler->Initialize(finalSource.Get(), fitW, fitH, WICBitmapInterpolationModeFant))) {
            finalSource.Reset(clampScaler.Detach());
            outW = fitW;
            outH = fitH;
        }
    }

    uint8_t* bits = nullptr;
    HBITMAP hbmp = CreateTopDownBgraBitmap(outW, outH, &bits);
    if (!hbmp) return E_OUTOFMEMORY;

    const UINT stride = outW * 4;
    const UINT bufferSize = stride * outH;
    hr = finalSource->CopyPixels(nullptr, stride, bufferSize, bits);
    if (FAILED(hr)) {
        DeleteObject(hbmp);
        return hr;
    }

    *phbmp = hbmp;
    *pdwAlpha = HasTransparency(bits, static_cast<size_t>(outW) * outH) ? WTSAT_ARGB : WTSAT_RGB;
    return S_OK;
}

HRESULT DecodeWicFile(const std::wstring& path, UINT cx, HBITMAP* phbmp, WTS_ALPHATYPE* pdwAlpha) {
    ComPtr<IWICImagingFactory> factory;
    HRESULT hr = CoCreateInstance(
        CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER,
        IID_PPV_ARGS(factory.ReleaseAndGetAddressOf()));
    if (FAILED(hr) || !factory) return FAILED(hr) ? hr : E_FAIL;

    ComPtr<IWICBitmapDecoder> decoder;
    hr = factory->CreateDecoderFromFilename(
        path.c_str(), nullptr, GENERIC_READ,
        WICDecodeMetadataCacheOnDemand, decoder.ReleaseAndGetAddressOf());
    if (FAILED(hr) || !decoder) return FAILED(hr) ? hr : E_FAIL;

    return DecodeWicFromDecoder(factory.Get(), decoder.Get(), cx, phbmp, pdwAlpha);
}

HRESULT DecodeWicMemory(const uint8_t* data, UINT size, UINT cx, HBITMAP* phbmp, WTS_ALPHATYPE* pdwAlpha) {
    if (!data || size == 0) return E_INVALIDARG;

    ComPtr<IWICImagingFactory> factory;
    HRESULT hr = CoCreateInstance(
        CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER,
        IID_PPV_ARGS(factory.ReleaseAndGetAddressOf()));
    if (FAILED(hr) || !factory) return FAILED(hr) ? hr : E_FAIL;

    ComPtr<IStream> stream;
    stream.Reset(SHCreateMemStream(data, size));
    if (!stream) return E_OUTOFMEMORY;

    ComPtr<IWICBitmapDecoder> decoder;
    hr = factory->CreateDecoderFromStream(
        stream.Get(), nullptr, WICDecodeMetadataCacheOnDemand,
        decoder.ReleaseAndGetAddressOf());
    if (FAILED(hr) || !decoder) return FAILED(hr) ? hr : E_FAIL;

    return DecodeWicFromDecoder(factory.Get(), decoder.Get(), cx, phbmp, pdwAlpha);
}

// ---------------------------------------------------------------------------
// Fast embedded JPEG preview scanner for camera RAW files
// ---------------------------------------------------------------------------

struct JpegCandidate {
    uint64_t offset = 0;
    uint32_t length = 0;
    uint32_t width  = 0;
    uint32_t height = 0;

    uint64_t Pixels() const { return static_cast<uint64_t>(width) * height; }
    uint32_t MaxDim() const { return std::max(width, height); }
};

bool SeekAndRead(HANDLE hFile, uint64_t offset, void* dst, DWORD count, DWORD& outRead) {
    LARGE_INTEGER li{};
    li.QuadPart = static_cast<LONGLONG>(offset);
    if (!SetFilePointerEx(hFile, li, nullptr, FILE_BEGIN)) {
        outRead = 0;
        return false;
    }
    return ReadFile(hFile, dst, count, &outRead, nullptr) != FALSE;
}

bool IsLikelyJpegFirstMarker(uint8_t m) {
    return (m >= 0xE0 && m <= 0xEF) ||
           m == 0xDB || m == 0xC0 || m == 0xC1 || m == 0xC2 ||
           m == 0xC4 || m == 0xFE || m == 0xDD;
}

bool IsSofMarker(uint8_t m) {
    return m == 0xC0 || m == 0xC1 || m == 0xC2;
}

// Parses JPEG segment headers from SOI and locates matching EOI (FF D9).
bool ParseEmbeddedJpeg(HANDLE hFile, uint64_t fileSize, uint64_t startOffset, JpegCandidate& out) {
    if (startOffset + 16 >= fileSize) return false;
    const uint64_t maxEnd = std::min<uint64_t>(fileSize, startOffset + kMaxEmbeddedJpegBytes);

    uint64_t pos = startOffset + 2; // skip FF D8
    uint32_t width = 0, height = 0;
    bool foundSos = false;

    for (int seg = 0; seg < kMaxJpegSegments && pos + 2 <= maxEnd; ++seg) {
        uint8_t hdr[4]{};
        DWORD got = 0;
        if (!SeekAndRead(hFile, pos, hdr, 2, got) || got < 2) return false;
        if (hdr[0] != 0xFF) return false;

        // Skip fill bytes (FF FF ...).
        while (hdr[1] == 0xFF) {
            pos += 1;
            if (pos + 2 > maxEnd) return false;
            if (!SeekAndRead(hFile, pos + 1, &hdr[1], 1, got) || got < 1) return false;
        }
        const uint8_t marker = hdr[1];
        if (marker == 0x00 || marker == 0xD8 || marker == 0xD9) return false;

        // Standalone markers with no payload.
        if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7)) {
            pos += 2;
            continue;
        }

        if (!SeekAndRead(hFile, pos + 2, hdr + 2, 2, got) || got < 2) return false;
        const uint32_t segLen = (static_cast<uint32_t>(hdr[2]) << 8) | hdr[3];
        if (segLen < 2 || pos + 2 + segLen > maxEnd) return false;

        if (IsSofMarker(marker)) {
            if (segLen < 7) return false;
            uint8_t sof[5]{};
            if (!SeekAndRead(hFile, pos + 4, sof, 5, got) || got < 5) return false;
            height = (static_cast<uint32_t>(sof[1]) << 8) | sof[2];
            width  = (static_cast<uint32_t>(sof[3]) << 8) | sof[4];
            if (width < 64 || height < 64 || width > 20000 || height > 20000) return false;
        }

        pos += 2 + segLen;
        if (marker == 0xDA) { // Start Of Scan
            foundSos = true;
            break;
        }
    }

    if (!foundSos || width == 0 || height == 0) return false;

    // Scan entropy-coded data forward to find matching EOI (FF D9).
    std::vector<uint8_t> buf(kScanChunkBytes);
    uint64_t scanPos = pos;
    bool prevFF = false;
    while (scanPos < maxEnd) {
        const DWORD toRead = static_cast<DWORD>(std::min<uint64_t>(buf.size(), maxEnd - scanPos));
        DWORD got = 0;
        if (!SeekAndRead(hFile, scanPos, buf.data(), toRead, got) || got == 0) return false;

        for (DWORD i = 0; i < got; ++i) {
            const uint8_t b = buf[i];
            if (prevFF) {
                prevFF = false;
                if (b == 0xD9) {
                    const uint64_t endOffset = scanPos + i + 1;
                    const uint64_t len64 = endOffset - startOffset;
                    if (len64 < kMinThumbEmbeddedJpeg || len64 > kMaxEmbeddedJpegBytes) return false;
                    out.offset = startOffset;
                    out.length = static_cast<uint32_t>(len64);
                    out.width  = width;
                    out.height = height;
                    return true;
                }
                if (b == 0xFF) {
                    prevFF = true;
                }
            } else if (b == 0xFF) {
                prevFF = true;
            }
        }
        scanPos += got;
    }
    return false;
}

HRESULT TryExtractEmbeddedJpeg(const std::wstring& path, UINT cx, HBITMAP* phbmp, WTS_ALPHATYPE* pdwAlpha) {
    HANDLE hFile = CreateFileW(
        path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_DELETE,
        nullptr, OPEN_EXISTING, FILE_FLAG_SEQUENTIAL_SCAN, nullptr);
    if (hFile == INVALID_HANDLE_VALUE) return E_FAIL;

    LARGE_INTEGER fileSizeLi{};
    if (!GetFileSizeEx(hFile, &fileSizeLi) || fileSizeLi.QuadPart < static_cast<LONGLONG>(kMinThumbEmbeddedJpeg)) {
        CloseHandle(hFile);
        return E_FAIL;
    }
    const uint64_t fileSize = static_cast<uint64_t>(fileSizeLi.QuadPart);
    const uint64_t scanLimit = std::min<uint64_t>(fileSize, kMaxRawScanBytes);

    std::vector<uint8_t> chunk(kScanChunkBytes + 4);
    std::vector<JpegCandidate> candidates;
    candidates.reserve(8);

    uint64_t offset = 0;
    size_t carry = 0;
    while (offset < scanLimit && candidates.size() < 24) {
        const DWORD toRead = static_cast<DWORD>(std::min<uint64_t>(kScanChunkBytes, scanLimit - offset));
        DWORD got = 0;
        if (!SeekAndRead(hFile, offset, chunk.data() + carry, toRead, got) || got == 0) break;

        const size_t total = carry + got;
        const uint64_t baseOffset = offset - carry;
        size_t i = 0;
        bool jumped = false;
        while (i + 3 < total) {
            if (chunk[i] == 0xFF && chunk[i + 1] == 0xD8 && chunk[i + 2] == 0xFF &&
                IsLikelyJpegFirstMarker(chunk[i + 3])) {
                JpegCandidate cand{};
                if (ParseEmbeddedJpeg(hFile, fileSize, baseOffset + i, cand)) {
                    candidates.push_back(cand);
                    const uint64_t afterCand = cand.offset + cand.length;
                    if (afterCand > baseOffset && afterCand < baseOffset + total) {
                        i = static_cast<size_t>(afterCand - baseOffset);
                        continue;
                    }
                    // Jump right past this embedded JPEG to avoid re-scanning nested streams.
                    offset = std::min<uint64_t>(scanLimit, afterCand);
                    carry = 0;
                    jumped = true;
                    break;
                }
            }
            ++i;
        }

        if (jumped) {
            continue;
        }
        offset += got;
        carry = (total >= 3) ? 3 : total;
        if (carry > 0) {
            std::memmove(chunk.data(), chunk.data() + total - carry, carry);
        }
    }

    if (candidates.empty()) {
        CloseHandle(hFile);
        return E_FAIL;
    }

    // Prefer the smallest candidate that still meets/exceeds cx; otherwise pick the largest.
    std::sort(candidates.begin(), candidates.end(), [cx](const JpegCandidate& a, const JpegCandidate& b) {
        const bool aEnough = a.MaxDim() >= cx;
        const bool bEnough = b.MaxDim() >= cx;
        if (aEnough != bEnough) return aEnough;
        if (aEnough) {
            if (a.Pixels() != b.Pixels()) return a.Pixels() < b.Pixels();
            return a.length < b.length;
        }
        if (a.Pixels() != b.Pixels()) return a.Pixels() > b.Pixels();
        return a.length > b.length;
    });

    HRESULT hr = E_FAIL;
    std::vector<uint8_t> jpegBuf;
    for (const JpegCandidate& cand : candidates) {
        jpegBuf.resize(cand.length);
        DWORD totalRead = 0;
        bool readOk = true;
        while (totalRead < cand.length) {
            DWORD got = 0;
            if (!SeekAndRead(hFile, cand.offset + totalRead, jpegBuf.data() + totalRead,
                             cand.length - totalRead, got) || got == 0) {
                readOk = false;
                break;
            }
            totalRead += got;
        }
        if (!readOk) continue;

        if (SUCCEEDED(DecodeWicMemory(jpegBuf.data(), cand.length, cx, phbmp, pdwAlpha))) {
            hr = S_OK;
            break;
        }
    }

    CloseHandle(hFile);
    return hr;
}

// ---------------------------------------------------------------------------
// Dynamic ffshim.dll loader (loaded from same directory as ProPlayerThumb.dll)
// ---------------------------------------------------------------------------

struct FfShimApi {
    using FnCreate    = void*   (__cdecl*)(void);
    using FnDestroy   = void    (__cdecl*)(void*);
    using FnOpen      = int32_t (__cdecl*)(void*, const char*, int32_t);
    using FnGetInfo   = int32_t (__cdecl*)(void*, FFPInfo*);
    using FnGrab      = int32_t (__cdecl*)(void*, int64_t, int32_t, int32_t, uint8_t*);
    using FnSeek      = int32_t (__cdecl*)(void*, int64_t);
    using FnNextFrame = int32_t (__cdecl*)(void*, FFPFrame*);

    HMODULE     module    = nullptr;
    FnCreate    create    = nullptr;
    FnDestroy   destroy   = nullptr;
    FnOpen      open      = nullptr;
    FnGetInfo   getInfo   = nullptr;
    FnGrab      grab      = nullptr;
    FnSeek      seekUs    = nullptr;
    FnNextFrame nextFrame = nullptr;
};

INIT_ONCE g_ffShimOnce = INIT_ONCE_STATIC_INIT;
FfShimApi g_ffShim{};

BOOL CALLBACK InitFfShimCallback(PINIT_ONCE, PVOID, PVOID*) {
    const std::wstring dir = GetModuleDirectory();
    if (dir.empty()) return TRUE;

    const std::wstring dllPath = dir + L"\\ffshim.dll";
    HMODULE mod = LoadLibraryExW(
        dllPath.c_str(), nullptr,
        LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_DEFAULT_DIRS);
    if (!mod) return TRUE;

    auto create    = reinterpret_cast<FfShimApi::FnCreate>(GetProcAddress(mod, "ffp_create"));
    auto destroy   = reinterpret_cast<FfShimApi::FnDestroy>(GetProcAddress(mod, "ffp_destroy"));
    auto open      = reinterpret_cast<FfShimApi::FnOpen>(GetProcAddress(mod, "ffp_open"));
    auto getInfo   = reinterpret_cast<FfShimApi::FnGetInfo>(GetProcAddress(mod, "ffp_get_info"));
    auto grab      = reinterpret_cast<FfShimApi::FnGrab>(GetProcAddress(mod, "ffp_grab_bgra"));
    auto seekUs    = reinterpret_cast<FfShimApi::FnSeek>(GetProcAddress(mod, "ffp_seek_us"));
    auto nextFrame = reinterpret_cast<FfShimApi::FnNextFrame>(GetProcAddress(mod, "ffp_next_frame"));

    if (!create || !destroy || !open || !getInfo || !grab) {
        FreeLibrary(mod);
        return TRUE;
    }

    g_ffShim.module    = mod;
    g_ffShim.create    = create;
    g_ffShim.destroy   = destroy;
    g_ffShim.open      = open;
    g_ffShim.getInfo   = getInfo;
    g_ffShim.grab      = grab;
    g_ffShim.seekUs    = seekUs;
    g_ffShim.nextFrame = nextFrame;
    return TRUE;
}

const FfShimApi* GetFfShim() {
    InitOnceExecuteOnce(&g_ffShimOnce, InitFfShimCallback, nullptr, nullptr);
    return g_ffShim.module ? &g_ffShim : nullptr;
}

std::string WideToUtf8(const std::wstring& s) {
    if (s.empty()) return {};
    const int needed = WideCharToMultiByte(
        CP_UTF8, 0, s.c_str(), static_cast<int>(s.size()), nullptr, 0, nullptr, nullptr);
    if (needed <= 0) return {};
    std::string out(static_cast<size_t>(needed), '\0');
    WideCharToMultiByte(
        CP_UTF8, 0, s.c_str(), static_cast<int>(s.size()), out.data(), needed, nullptr, nullptr);
    return out;
}

void CopyRotatedBgra(
    const uint8_t* src, UINT srcW, UINT srcH,
    int rotation,
    uint8_t* dst, UINT dstW, UINT dstH)
{
    const auto* s32 = reinterpret_cast<const uint32_t*>(src);
    auto* d32 = reinterpret_cast<uint32_t*>(dst);

    if (rotation == 90) {
        for (UINT y = 0; y < srcH; ++y) {
            for (UINT x = 0; x < srcW; ++x) {
                d32[static_cast<size_t>(x) * dstW + (srcH - 1 - y)] =
                    s32[static_cast<size_t>(y) * srcW + x];
            }
        }
    } else if (rotation == 180) {
        for (UINT y = 0; y < srcH; ++y) {
            for (UINT x = 0; x < srcW; ++x) {
                d32[static_cast<size_t>(srcH - 1 - y) * dstW + (srcW - 1 - x)] =
                    s32[static_cast<size_t>(y) * srcW + x];
            }
        }
    } else if (rotation == 270) {
        for (UINT y = 0; y < srcH; ++y) {
            for (UINT x = 0; x < srcW; ++x) {
                d32[static_cast<size_t>(srcW - 1 - x) * dstW + y] =
                    s32[static_cast<size_t>(y) * srcW + x];
            }
        }
    } else {
        std::memcpy(dst, src, static_cast<size_t>(dstW) * dstH * 4);
    }
}

// Sample a single plane (8-bit or 9..16-bit LSB-aligned LE) at (x, y).
inline float SamplePlane(const uint8_t* base, int32_t stride, int32_t x, int32_t y, int32_t depth) {
    if (depth > 8) {
        const auto* row = reinterpret_cast<const uint16_t*>(base + static_cast<ptrdiff_t>(y) * stride);
        return static_cast<float>(row[x]);
    }
    return static_cast<float>(base[static_cast<ptrdiff_t>(y) * stride + x]);
}

// Downscale an alpha-carrying FFPFrame into straight BGRA (preserving true alpha,
// since ffp_grab_bgra forces alpha=255 for WinUI).
bool GrabAlphaFrameBgra(
    const FfShimApi* api,
    void* handle,
    int64_t targetUs,
    UINT dstW,
    UINT dstH,
    std::vector<uint8_t>& outBgra)
{
    if (!api->seekUs || !api->nextFrame || dstW == 0 || dstH == 0) return false;

    if (api->seekUs(handle, targetUs) < 0 && targetUs > 0) {
        api->seekUs(handle, 0);
    }

    FFPFrame fr{};
    bool gotFrame = false;
    for (int i = 0; i < 400; ++i) {
        const int32_t r = api->nextFrame(handle, &fr);
        if (r == -EAGAIN) continue;
        if (r == 0 || r < 0) break;
        if (fr.pts_us >= targetUs) {
            gotFrame = true;
            break;
        }
    }
    if (!gotFrame && targetUs > 0) {
        if (api->seekUs(handle, 0) >= 0) {
            for (int i = 0; i < 400; ++i) {
                const int32_t r = api->nextFrame(handle, &fr);
                if (r == -EAGAIN) continue;
                if (r <= 0) break;
                gotFrame = true;
                break;
            }
        }
    }
    if (!gotFrame || fr.width <= 0 || fr.height <= 0 || !fr.has_alpha || !fr.data[0]) {
        return false;
    }

    const int32_t srcW = fr.width;
    const int32_t srcH = fr.height;
    const bool isRgba = (fr.layout == 1);
    const bool isYuva = (fr.layout == 0 && fr.plane_count >= 4 &&
                         fr.alpha_plane >= 0 && fr.alpha_plane < 4 &&
                         fr.data[1] && fr.data[2] && fr.data[fr.alpha_plane]);
    if (!isRgba && !isYuva) return false;

    // Color matrix constants matching VideoRenderer.cs.
    float kr = 0.2126f, kb = 0.0722f;
    switch (fr.color_space) {
    case 9:
    case 10:
        kr = 0.2627f; kb = 0.0593f; break;
    case 1:
        kr = 0.2126f; kb = 0.0722f; break;
    case 4:
    case 5:
    case 6:
        kr = 0.299f; kb = 0.114f; break;
    default:
        if (srcH >= 720) { kr = 0.2126f; kb = 0.0722f; }
        else { kr = 0.299f; kb = 0.114f; }
        break;
    }
    const float kg = 1.0f - kr - kb;
    const float rv = 2.0f * (1.0f - kr);
    const float bu = 2.0f * (1.0f - kb);
    const float gu = -(2.0f * kb * (1.0f - kb) / kg);
    const float gv = -(2.0f * kr * (1.0f - kr) / kg);

    const int32_t depth = std::max(8, std::min(16, fr.depth));
    const float maxVal = static_cast<float>((1 << depth) - 1);
    const float shiftScale = static_cast<float>(1 << (depth - 8));
    const bool limited = (fr.color_range != 2); // 2 = AVCOL_RANGE_JPEG (full)
    const int32_t ssW = std::max(1, fr.subsample_w);
    const int32_t ssH = std::max(1, fr.subsample_h);
    const int32_t cW = std::max(1, (srcW + ssW - 1) / ssW);
    const int32_t cH = std::max(1, (srcH + ssH - 1) / ssH);

    // Output premultiplied float RGBA accumulated during area downscale, packed to straight BGRA.
    outBgra.resize(static_cast<size_t>(dstW) * dstH * 4);
    const float sxRatio = static_cast<float>(srcW) / static_cast<float>(dstW);
    const float syRatio = static_cast<float>(srcH) / static_cast<float>(dstH);

    for (UINT dy = 0; dy < dstH; ++dy) {
        const int32_t y0 = std::max(0, std::min(srcH - 1, static_cast<int32_t>(std::floor(dy * syRatio))));
        const int32_t y1 = std::max(y0 + 1, std::min(srcH, static_cast<int32_t>(std::ceil((dy + 1) * syRatio))));
        const int32_t stepY = std::max(1, (y1 - y0) / 6);

        for (UINT dx = 0; dx < dstW; ++dx) {
            const int32_t x0 = std::max(0, std::min(srcW - 1, static_cast<int32_t>(std::floor(dx * sxRatio))));
            const int32_t x1 = std::max(x0 + 1, std::min(srcW, static_cast<int32_t>(std::ceil((dx + 1) * sxRatio))));
            const int32_t stepX = std::max(1, (x1 - x0) / 6);

            float sumR = 0.0f, sumG = 0.0f, sumB = 0.0f, sumA = 0.0f;
            int count = 0;

            for (int32_t sy = y0; sy < y1; sy += stepY) {
                for (int32_t sx = x0; sx < x1; sx += stepX) {
                    float r = 0.0f, g = 0.0f, b = 0.0f, a = 1.0f;
                    if (isRgba) {
                        const uint8_t* p = fr.data[0] + static_cast<ptrdiff_t>(sy) * fr.linesize[0] + sx * 4;
                        r = p[0] / 255.0f;
                        g = p[1] / 255.0f;
                        b = p[2] / 255.0f;
                        a = p[3] / 255.0f;
                    } else {
                        const int32_t cx = std::min(cW - 1, sx / ssW);
                        const int32_t cy = std::min(cH - 1, sy / ssH);
                        const float rawY = SamplePlane(fr.data[0], fr.linesize[0], sx, sy, depth);
                        const float rawU = SamplePlane(fr.data[1], fr.linesize[1], cx, cy, depth);
                        const float rawV = SamplePlane(fr.data[2], fr.linesize[2], cx, cy, depth);
                        const float rawA = SamplePlane(fr.data[fr.alpha_plane], fr.linesize[fr.alpha_plane], sx, sy, depth);

                        float yN, uN, vN;
                        if (limited) {
                            yN = (rawY - 16.0f * shiftScale) / (219.0f * shiftScale);
                            uN = (rawU - 128.0f * shiftScale) / (224.0f * shiftScale);
                            vN = (rawV - 128.0f * shiftScale) / (224.0f * shiftScale);
                        } else {
                            yN = rawY / maxVal;
                            uN = (rawU - 128.0f * shiftScale) / maxVal;
                            vN = (rawV - 128.0f * shiftScale) / maxVal;
                        }
                        r = Clamp01(yN + rv * vN);
                        g = Clamp01(yN + gu * uN + gv * vN);
                        b = Clamp01(yN + bu * uN);
                        a = Clamp01(rawA / maxVal);
                    }
                    sumR += r * a;
                    sumG += g * a;
                    sumB += b * a;
                    sumA += a;
                    ++count;
                }
            }

            const float invN = (count > 0) ? (1.0f / static_cast<float>(count)) : 0.0f;
            const float pmR = sumR * invN;
            const float pmG = sumG * invN;
            const float pmB = sumB * invN;
            const float avgA = sumA * invN;

            // Convert premultiplied average to straight BGRA for rotation/compositing.
            uint8_t* dst = &outBgra[(static_cast<size_t>(dy) * dstW + dx) * 4];
            if (avgA > 1e-5f) {
                dst[0] = ToByte(pmB / avgA);
                dst[1] = ToByte(pmG / avgA);
                dst[2] = ToByte(pmR / avgA);
                dst[3] = ToByte(avgA);
            } else {
                dst[0] = dst[1] = dst[2] = dst[3] = 0;
            }
        }
    }
    return true;
}

// Composite straight BGRA pixels over a subtle dark/mid checkerboard (#2A2E38 / #1D2028, 10px squares).
void CompositeOverCheckerboard(uint8_t* bgra, UINT width, UINT height) {
    constexpr float kLightR = 0x2A / 255.0f;
    constexpr float kLightG = 0x2E / 255.0f;
    constexpr float kLightB = 0x38 / 255.0f;
    constexpr float kDarkR  = 0x1D / 255.0f;
    constexpr float kDarkG  = 0x20 / 255.0f;
    constexpr float kDarkB  = 0x28 / 255.0f;
    constexpr UINT  kCell   = 10U;

    for (UINT y = 0; y < height; ++y) {
        const UINT cy = y / kCell;
        uint8_t* row = bgra + static_cast<size_t>(y) * width * 4;
        for (UINT x = 0; x < width; ++x) {
            const bool isLight = (((x / kCell) + cy) & 1U) == 0U;
            const float bgR = isLight ? kLightR : kDarkR;
            const float bgG = isLight ? kLightG : kDarkG;
            const float bgB = isLight ? kLightB : kDarkB;

            uint8_t* p = row + x * 4;
            const float a = static_cast<float>(p[3]) / 255.0f;
            const float invA = 1.0f - a;
            p[0] = ToByte((static_cast<float>(p[0]) / 255.0f) * a + bgB * invA);
            p[1] = ToByte((static_cast<float>(p[1]) / 255.0f) * a + bgG * invA);
            p[2] = ToByte((static_cast<float>(p[2]) / 255.0f) * a + bgR * invA);
            p[3] = 255;
        }
    }
}

HRESULT DecodeWithFfShim(const std::wstring& path, UINT cx, HBITMAP* phbmp, WTS_ALPHATYPE* pdwAlpha) {
    const FfShimApi* api = GetFfShim();
    if (!api) return E_FAIL;

    const std::string utf8 = WideToUtf8(path);
    if (utf8.empty()) return E_FAIL;

    void* handle = api->create();
    if (!handle) return E_OUTOFMEMORY;

    struct HandleGuard {
        const FfShimApi* api;
        void* h;
        ~HandleGuard() { if (h) api->destroy(h); }
    } guard{ api, handle };

    if (api->open(handle, utf8.c_str(), 0) < 0) {
        return E_FAIL;
    }

    FFPInfo info{};
    if (api->getInfo(handle, &info) < 0 || info.width <= 0 || info.height <= 0) {
        return E_FAIL;
    }

    UINT grabW = 0, grabH = 0;
    ComputeFitSize(static_cast<UINT>(info.width), static_cast<UINT>(info.height), cx, grabW, grabH);
    if (grabW == 0 || grabH == 0) return E_FAIL;

    int64_t targetUs = 0;
    if (info.duration_us > 0) {
        targetUs = std::min<int64_t>((info.duration_us * 15) / 100, 5'000'000LL);
    }

    std::vector<uint8_t> raw;
    bool compositedAlpha = false;
    if (info.has_alpha != 0 && GrabAlphaFrameBgra(api, handle, targetUs, grabW, grabH, raw)) {
        compositedAlpha = true;
    } else {
        raw.resize(static_cast<size_t>(grabW) * grabH * 4);
        int32_t ret = api->grab(
            handle, targetUs, static_cast<int32_t>(grabW), static_cast<int32_t>(grabH), raw.data());
        if (ret <= 0 && targetUs > 0) {
            ret = api->grab(
                handle, 0, static_cast<int32_t>(grabW), static_cast<int32_t>(grabH), raw.data());
        }
        if (ret <= 0) return E_FAIL;
    }

    const int rot = (info.rotation == 90 || info.rotation == 180 || info.rotation == 270)
                    ? info.rotation : 0;
    const UINT outW = (rot == 90 || rot == 270) ? grabH : grabW;
    const UINT outH = (rot == 90 || rot == 270) ? grabW : grabH;

    uint8_t* bits = nullptr;
    HBITMAP hbmp = CreateTopDownBgraBitmap(outW, outH, &bits);
    if (!hbmp) return E_OUTOFMEMORY;

    CopyRotatedBgra(raw.data(), grabW, grabH, rot, bits, outW, outH);
    if (compositedAlpha) {
        CompositeOverCheckerboard(bits, outW, outH);
    }
    *phbmp = hbmp;
    *pdwAlpha = WTSAT_RGB;
    return S_OK;
}

// ---------------------------------------------------------------------------
// COM Thumbnail Provider & Class Factory
// ---------------------------------------------------------------------------

class CProPlayerThumbProvider final : public IInitializeWithFile, public IThumbnailProvider {
public:
    CProPlayerThumbProvider() {
        g_dllRefCount.fetch_add(1, std::memory_order_relaxed);
    }

    ~CProPlayerThumbProvider() {
        g_dllRefCount.fetch_sub(1, std::memory_order_relaxed);
    }

    // IUnknown
    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IThumbnailProvider)) {
            *ppv = static_cast<IThumbnailProvider*>(this);
        } else if (IsEqualIID(riid, IID_IInitializeWithFile)) {
            *ppv = static_cast<IInitializeWithFile*>(this);
        } else {
            return E_NOINTERFACE;
        }
        AddRef();
        return S_OK;
    }

    IFACEMETHODIMP_(ULONG) AddRef() override {
        return static_cast<ULONG>(m_refCount.fetch_add(1, std::memory_order_relaxed) + 1);
    }

    IFACEMETHODIMP_(ULONG) Release() override {
        const long ref = m_refCount.fetch_sub(1, std::memory_order_acq_rel) - 1;
        if (ref == 0) {
            delete this;
        }
        return static_cast<ULONG>(ref);
    }

    // IInitializeWithFile
    IFACEMETHODIMP Initialize(LPCWSTR pszFilePath, DWORD) override {
        if (!pszFilePath || pszFilePath[0] == L'\0') return E_INVALIDARG;
        AcquireSRWLockExclusive(&m_lock);
        if (!m_path.empty()) {
            ReleaseSRWLockExclusive(&m_lock);
            return HRESULT_FROM_WIN32(ERROR_ALREADY_INITIALIZED);
        }
        m_path = pszFilePath;
        ReleaseSRWLockExclusive(&m_lock);
        return S_OK;
    }

    // IThumbnailProvider
    IFACEMETHODIMP GetThumbnail(UINT cx, HBITMAP* phbmp, WTS_ALPHATYPE* pdwAlpha) override {
        if (!phbmp || !pdwAlpha) return E_POINTER;
        *phbmp = nullptr;
        *pdwAlpha = WTSAT_UNKNOWN;
        if (cx == 0) return E_INVALIDARG;
        if (cx > kMaxThumbnailDimension) cx = kMaxThumbnailDimension;

        std::wstring path;
        AcquireSRWLockShared(&m_lock);
        path = m_path;
        ReleaseSRWLockShared(&m_lock);
        if (path.empty()) return E_UNEXPECTED;

        const wchar_t* ext = GetFileExtension(path);
        const MediaKind kind = ClassifyExtension(ext);

        if (kind == MediaKind::Audio) {
            return RenderAudioTile(cx, phbmp, pdwAlpha);
        }

        if (kind == MediaKind::RawImage) {
            if (SUCCEEDED(TryExtractEmbeddedJpeg(path, cx, phbmp, pdwAlpha))) return S_OK;
            if (SUCCEEDED(DecodeWicFile(path, cx, phbmp, pdwAlpha))) return S_OK;
            return DecodeWithFfShim(path, cx, phbmp, pdwAlpha);
        }

        if (kind == MediaKind::StandardImage) {
            if (SUCCEEDED(DecodeWicFile(path, cx, phbmp, pdwAlpha))) return S_OK;
            return DecodeWithFfShim(path, cx, phbmp, pdwAlpha);
        }

        // Video, RAW-video, or fallback for any other registered format.
        return DecodeWithFfShim(path, cx, phbmp, pdwAlpha);
    }

private:
    std::atomic<long> m_refCount{ 1 };
    SRWLOCK           m_lock = SRWLOCK_INIT;
    std::wstring      m_path;
};

class CClassFactory final : public IClassFactory {
public:
    CClassFactory() {
        g_dllRefCount.fetch_add(1, std::memory_order_relaxed);
    }

    ~CClassFactory() {
        g_dllRefCount.fetch_sub(1, std::memory_order_relaxed);
    }

    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IClassFactory)) {
            *ppv = static_cast<IClassFactory*>(this);
            AddRef();
            return S_OK;
        }
        return E_NOINTERFACE;
    }

    IFACEMETHODIMP_(ULONG) AddRef() override {
        return static_cast<ULONG>(m_refCount.fetch_add(1, std::memory_order_relaxed) + 1);
    }

    IFACEMETHODIMP_(ULONG) Release() override {
        const long ref = m_refCount.fetch_sub(1, std::memory_order_acq_rel) - 1;
        if (ref == 0) {
            delete this;
        }
        return static_cast<ULONG>(ref);
    }

    IFACEMETHODIMP CreateInstance(IUnknown* pUnkOuter, REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (pUnkOuter != nullptr) return CLASS_E_NOAGGREGATION;

        auto* provider = new (std::nothrow) CProPlayerThumbProvider();
        if (!provider) return E_OUTOFMEMORY;

        const HRESULT hr = provider->QueryInterface(riid, ppv);
        provider->Release();
        return hr;
    }

    IFACEMETHODIMP LockServer(BOOL fLock) override {
        if (fLock) {
            g_dllRefCount.fetch_add(1, std::memory_order_relaxed);
        } else {
            g_dllRefCount.fetch_sub(1, std::memory_order_relaxed);
        }
        return S_OK;
    }

private:
    std::atomic<long> m_refCount{ 1 };
};

// ---------------------------------------------------------------------------
// Per-user HKCU registration helpers
// ---------------------------------------------------------------------------

LONG SetRegString(HKEY root, const wchar_t* subKey, const wchar_t* valueName, const wchar_t* data) {
    HKEY hKey = nullptr;
    LONG status = RegCreateKeyExW(
        root, subKey, 0, nullptr, REG_OPTION_NON_VOLATILE, KEY_SET_VALUE, nullptr, &hKey, nullptr);
    if (status != ERROR_SUCCESS) return status;

    const DWORD bytes = static_cast<DWORD>((std::wcslen(data) + 1) * sizeof(wchar_t));
    status = RegSetValueExW(
        hKey, valueName, 0, REG_SZ, reinterpret_cast<const BYTE*>(data), bytes);
    RegCloseKey(hKey);
    return status;
}

template <size_t N>
HRESULT RegisterExtensionList(const wchar_t* const (&table)[N]) {
    for (size_t i = 0; i < N; ++i) {
        const std::wstring key =
            std::wstring(L"Software\\Classes\\") + table[i] + L"\\ShellEx\\" + kThumbProviderIid;
        const LONG st = SetRegString(HKEY_CURRENT_USER, key.c_str(), nullptr, kClsidString);
        if (st != ERROR_SUCCESS) {
            return HRESULT_FROM_WIN32(st);
        }
    }
    return S_OK;
}

template <size_t N>
void UnregisterExtensionList(const wchar_t* const (&table)[N]) {
    for (size_t i = 0; i < N; ++i) {
        const std::wstring key =
            std::wstring(L"Software\\Classes\\") + table[i] + L"\\ShellEx\\" + kThumbProviderIid;
        wchar_t existing[64]{};
        DWORD bytes = sizeof(existing);
        const LONG gr = RegGetValueW(
            HKEY_CURRENT_USER, key.c_str(), nullptr, RRF_RT_REG_SZ, nullptr, existing, &bytes);
        if (gr == ERROR_SUCCESS && _wcsicmp(existing, kClsidString) == 0) {
            RegDeleteTreeW(HKEY_CURRENT_USER, key.c_str());
        }
    }
}

} // namespace

BOOL APIENTRY DllMain(HINSTANCE hInstance, DWORD dwReason, LPVOID) {
    if (dwReason == DLL_PROCESS_ATTACH) {
        g_hModule = hInstance;
        DisableThreadLibraryCalls(hInstance);
    }
    return TRUE;
}

STDAPI DllGetClassObject(REFCLSID rclsid, REFIID riid, LPVOID* ppv) {
    if (!ppv) return E_POINTER;
    *ppv = nullptr;
    if (!IsEqualCLSID(rclsid, CLSID_ProPlayerThumb)) {
        return CLASS_E_CLASSNOTAVAILABLE;
    }
    auto* factory = new (std::nothrow) CClassFactory();
    if (!factory) return E_OUTOFMEMORY;

    const HRESULT hr = factory->QueryInterface(riid, ppv);
    factory->Release();
    return hr;
}

STDAPI DllCanUnloadNow() {
    return g_dllRefCount.load(std::memory_order_acquire) == 0 ? S_OK : S_FALSE;
}

STDAPI DllRegisterServer() {
    const std::wstring dllPath = GetModuleFullPath();
    if (dllPath.empty()) return E_FAIL;

    const std::wstring clsidKey = std::wstring(L"Software\\Classes\\CLSID\\") + kClsidString;
    const std::wstring inprocKey = clsidKey + L"\\InprocServer32";

    LONG st = SetRegString(HKEY_CURRENT_USER, clsidKey.c_str(), nullptr, kFriendlyName);
    if (st != ERROR_SUCCESS) return HRESULT_FROM_WIN32(st);

    st = SetRegString(HKEY_CURRENT_USER, inprocKey.c_str(), nullptr, dllPath.c_str());
    if (st != ERROR_SUCCESS) return HRESULT_FROM_WIN32(st);

    st = SetRegString(HKEY_CURRENT_USER, inprocKey.c_str(), L"ThreadingModel", L"Both");
    if (st != ERROR_SUCCESS) return HRESULT_FROM_WIN32(st);

    HRESULT hr = RegisterExtensionList(kAudioExtensions);
    if (FAILED(hr)) return hr;
    hr = RegisterExtensionList(kRawExtensions);
    if (FAILED(hr)) return hr;
    hr = RegisterExtensionList(kStandardImageExtensions);
    if (FAILED(hr)) return hr;
    hr = RegisterExtensionList(kVideoExtensions);
    if (FAILED(hr)) return hr;

    SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, nullptr, nullptr);
    return S_OK;
}

STDAPI DllUnregisterServer() {
    UnregisterExtensionList(kAudioExtensions);
    UnregisterExtensionList(kRawExtensions);
    UnregisterExtensionList(kStandardImageExtensions);
    UnregisterExtensionList(kVideoExtensions);

    const std::wstring clsidKey = std::wstring(L"Software\\Classes\\CLSID\\") + kClsidString;
    const LONG st = RegDeleteTreeW(HKEY_CURRENT_USER, clsidKey.c_str());
    SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, nullptr, nullptr);
    if (st != ERROR_SUCCESS && st != ERROR_FILE_NOT_FOUND) {
        return HRESULT_FROM_WIN32(st);
    }
    return S_OK;
}
