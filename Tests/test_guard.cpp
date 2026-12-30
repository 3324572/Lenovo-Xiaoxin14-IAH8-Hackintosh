#if defined(__has_include)
#  if __has_include("../WhateverXe/kern_wex_linear_guard.hpp")
#    include "../WhateverXe/kern_wex_linear_guard.hpp"
#  else
#    include "kern_wex_linear_guard.hpp"
#  endif
#else
#  include "kern_wex_linear_guard.hpp"
#endif
#include <cassert>
#include <cstdio>
#include <cstring>
#include <vector>

namespace WEXLinearGuard { State gState{}; }
using namespace WEXLinearGuard;

struct FakeAccess {
    alignas(16) uint8_t raw[0x80];
    volatile uint8_t *mmioBase() const { return *reinterpret_cast<volatile uint8_t *const *>(raw + 0x50); }
    uint32_t mmioBytes() const { return *reinterpret_cast<const uint32_t *>(raw + 0x60); }
};

static void resetFake(FakeAccess &fa, std::vector<uint8_t> &mmio) {
    gState = State{};
    memset(fa.raw, 0, sizeof(fa.raw));
    *reinterpret_cast<volatile uint8_t **>(fa.raw + 0x50) = mmio.data();
    *reinterpret_cast<uint32_t *>(fa.raw + 0x60) = (uint32_t)mmio.size();
    auto *ctl = reinterpret_cast<uint32_t *>(mmio.data() + kPlaneCtlA);
    *ctl = 0x94000008U; // firmware console: enabled, linear
    for (unsigned b = 0; b < 3; ++b)
        *reinterpret_cast<uint32_t *>(mmio.data() + kPlaneSurfA + b * kBankStep) = 0U;
}

int main() {
    std::vector<uint8_t> mmio(0x80000, 0);
    FakeAccess fa{};
    resetFake(fa, mmio);

    // 1. Lazy capture on first guard write, Y-tile write while surf==0 -> forced linear 0x94000008.
    if (!gState.armed) wexConsGuardCaptureMMIO(fa.mmioBase(), fa.mmioBytes());
    assert(gState.armed == 1);
    uint32_t v = wexGuardPlaneWriteMMIO(&fa, 0x70180, 0x94001008U);
    assert(v == 0x94000008U);

    // 2. Linear write unchanged.
    assert(wexGuardPlaneWriteMMIO(&fa, 0x70180, 0x94000008U) == 0x94000008U);

    // 3. Normal desktop once PLANE_SURF moved to native tiled buffer -> untouched.
    *reinterpret_cast<uint32_t *>(mmio.data() + kPlaneSurfA) = 0x400000U;
    assert(wexGuardPlaneWriteMMIO(&fa, 0x70180, 0x94001008U) == 0x94001008U);

    // 4. Pipe B / Pipe C bank offsets work too (B surf moved, A surf=0 console).
    assert(wexGuardPlaneWriteMMIO(&fa, 0x71180, 0x94001008U) == 0x94000008U);
    *reinterpret_cast<uint32_t *>(mmio.data() + kPlaneSurfA + kBankStep) = 0x800000U;
    assert(wexGuardPlaneWriteMMIO(&fa, 0x71180, 0x94001008U) == 0x94001008U);

    // 5. Non-PLANE_CTL register untouched even at nearby offsets.
    assert(wexGuardPlaneWriteMMIO(&fa, 0xC8258U, 0x94001008U) == 0x94001008U);
    assert(wexGuardPlaneWriteMMIO(&fa, 0x70188U, 0x94001008U) == 0x94001008U); // stride untouched
    assert(wexGuardPlaneWriteMMIO(&fa, 0x70184U, 0x94001008U) == 0x94001008U);

    // 6. Disable write (bit31=0) untouched; shutdown return to console surf=0 guarded.
    assert(wexGuardPlaneWriteMMIO(&fa, 0x70180, 0x14001008U) == 0x14001008U);
    *reinterpret_cast<uint32_t *>(mmio.data() + kPlaneSurfA) = 0U;
    assert(wexGuardPlaneWriteMMIO(&fa, 0x70180, 0x94001008U) == 0x94000008U);
    assert(gState.guardHits >= 3);

    // 7. Never arms on non-linear initial state.
    gState = State{};
    *reinterpret_cast<uint32_t *>(mmio.data() + kPlaneCtlA) = 0x94001008U;
    wexConsGuardCaptureMMIO(fa.mmioBase(), fa.mmioBytes());
    assert(gState.armed == 0);

    printf("WEXLinearGuard: all 7 unit scenarios PASSED\n");
    return 0;
}
