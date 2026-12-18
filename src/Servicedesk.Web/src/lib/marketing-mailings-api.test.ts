import { describe, expect, it } from "vitest";
import { share } from "./marketing-mailings-api";

describe("share", () => {
  it("shows small shares with a decimal and nothing without a whole", () => {
    expect(share(0, 0)).toBe("—");
    expect(share(0, 40)).toBe("0%");
    expect(share(1, 300)).toBe("0.3%");
    expect(share(2, 40)).toBe("5%");
    expect(share(37, 100)).toBe("37%");
  });
});
