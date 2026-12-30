#ifndef WEX_LINEAR_PLANE_GUARD_HPP
#define WEX_LINEAR_PLANE_GUARD_HPP

#include <stdint.h>

// Pure MMIO linear-plane guard for Alder Lake / Display13 (issue #189).
//
// Root cause: native Display13 start switches PLANE_CTL tiling bits (bits 12:10)
// from linear (0x94000008) to Y-tile (0x94001008) for ~1s while PLANE_SURF still
// points to the firmware linear console surface (typically GGTT offset 0).
// The reverse transition occurs when returning to the console at shutdown.
//
// Design constraints:
//  - Pure direct MMIO loads through the caller's already-mapped BAR only.
//  - No locks / atomics with lock-prefix, no setProperty, no I/O on unmapped regs.
//  - The guard helpers never call original driver function pointers.
//  - Self-scoping: touches a write ONLY while that pipe's live PLANE_SURF still
//    equals the captured firmware console surface offset and the write is an
//    enabled non-linear PLANE_CTL write. Once PLANE_SURF advances to a native
//    tiled surface, normal Y-tiling writes pass through unmodified forever.
namespace WEXLinearGuard {

enum : uint32_t {
    kPlaneCtlA   = 0x70180U,
    kPlaneSurfA  = 0x7019CU,
    kBankStep    = 0x1000U,   // pipe A -> B -> C primary plane stride
    kNumBanks    = 3U,        // 0x70180, 0x71180, 0x72180 (see kern_xe.cpp line 8921)
    kPlaneEnable = 0x80000000U,
    kTilingMask  = 0x00007000U // PLANE_CTL bits 12:10 (0 = linear, 4 = Y-tile)
};

struct State {
    volatile uint32_t armed;
    volatile uint32_t surf[ kNumBanks ];
    volatile uint32_t guardHits;
};

extern State gState;

// Read BAR base/length from AppleIntelRegisterAccessManager (offsets verified
// against upstream kern_xe.cpp lines 21528-21532: base at +0x50, size at +0x60).
inline bool barFromAccess(void *access, volatile uint8_t **baseOut, uint32_t *bytesOut) {
    if (!access) return false;
    const auto a = reinterpret_cast<volatile uint8_t *>(access);
    auto base = *reinterpret_cast<volatile uint8_t *volatile *>(a + 0x50);
    auto bytes = *reinterpret_cast<const volatile uint32_t *>(a + 0x60);
    if (!base || bytes < (kPlaneSurfA + 2 * kBankStep + 4)) return false;
    *baseOut = base;
    *bytesOut = bytes;
    return true;
}

inline uint32_t mmioRead(volatile uint8_t *base, uint32_t bytes, uint32_t reg) {
    if (!base || reg > bytes - 4) return 0xFFFFFFFFU;
    return *reinterpret_cast<volatile uint32_t *>(base + reg);
}

// Capture firmware linear console state. Pure MMIO reads, no side effects.
inline void wexConsGuardCaptureMMIO(volatile uint8_t *base, uint32_t bytes) {
    if (!base || bytes < (kPlaneSurfA + 2 * kBankStep + 4)) return;
    // Check pipe A control enabled and currently linear; only arm on a linear boot console.
    const uint32_t ctlA = mmioRead(base, bytes, kPlaneCtlA);
    if (!(ctlA & kPlaneEnable) || (ctlA & kTilingMask) != 0) return;
    uint32_t s0 = mmioRead(base, bytes, kPlaneSurfA);
    uint32_t s1 = mmioRead(base, bytes, kPlaneSurfA + kBankStep);
    uint32_t s2 = mmioRead(base, bytes, kPlaneSurfA + 2 * kBankStep);
    // Compiler-only barrier; no lock prefix and no kernel function calls.
    __asm__ volatile("" ::: "memory");
    gState.surf[0] = s0;
    gState.surf[1] = s1;
    gState.surf[2] = s2;
    __asm__ volatile("" ::: "memory");
    gState.armed = 1U;
}

// Returns (possibly adjusted) register value for a PLANE_CTL write.
// Does not invoke original function pointers and performs no kernel I/O.
inline uint32_t wexGuardPlaneWriteMMIO(void *access, uint32_t reg, uint32_t value) {
    if (!gState.armed) return value;
    if (reg < kPlaneCtlA) return value;
    const uint32_t delta = reg - kPlaneCtlA;
    if ((delta % kBankStep) != 0 || (delta / kBankStep) >= kNumBanks) return value;
    // Only guard plane-enable transitions into a non-linear tiling mode.
    if (!(value & kPlaneEnable) || (value & kTilingMask) == 0) return value;
    volatile uint8_t *base = nullptr;
    uint32_t bytes = 0;
    if (!barFromAccess(access, &base, &bytes)) return value;
    const uint32_t bank = delta / kBankStep;
    const uint32_t surfNow = mmioRead(base, bytes, kPlaneSurfA + bank * kBankStep);
    // Only rewrite while plane surface still points at captured firmware console.
    if (surfNow == gState.surf[bank]) {
        ++gState.guardHits;
        return value & ~kTilingMask;
    }
    return value;
}

} // namespace WEXLinearGuard

#endif // WEX_LINEAR_PLANE_GUARD_HPP
