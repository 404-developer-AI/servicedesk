import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { AuthUser } from "@/auth/authStore";
import { addressQuery, mailPreferencesApi, type MailPreferences } from "@/lib/marketing-api";
import { passesNavFlagGate } from "@/shell/navFlagGates";
import { describeRules } from "./components/segmentRules";
import { PublicMailPreferencesPage } from "./PublicMailPreferencesPage";

const data: MailPreferences = {
  email: "a…@example.com",
  senderName: "Example BV",
  unsubscribedFromAll: false,
  categories: [
    { id: "news", name: "Newsletter", description: "", unsubscribed: false },
    { id: "promo", name: "Promotions", description: "", unsubscribed: true },
  ],
  serviceCategories: [{ name: "Security warnings", description: "" }],
};

function show() {
  render(
    <QueryClientProvider client={new QueryClient()}>
      <PublicMailPreferencesPage token="t" />
    </QueryClientProvider>,
  );
}

describe("mail preferences page", () => {
  beforeEach(() => { vi.restoreAllMocks(); });

  it("changes nothing by opening it and unsubscribes from all with one click", async () => {
    vi.spyOn(mailPreferencesApi, "get").mockResolvedValue(data);
    const save = vi.spyOn(mailPreferencesApi, "save").mockResolvedValue({ ...data, unsubscribedFromAll: true });
    show();
    const button = await screen.findByRole("button", { name: "Unsubscribe from all marketing mail" });
    expect(save).not.toHaveBeenCalled();
    await userEvent.click(button);
    expect(save).toHaveBeenCalledWith("t", true, ["promo"]);
    expect(await screen.findByText("You are unsubscribed from all marketing mail.")).toBeInTheDocument();
  });

  it("saves the categories that are not ticked as unsubscribed", async () => {
    vi.spyOn(mailPreferencesApi, "get").mockResolvedValue(data);
    const save = vi.spyOn(mailPreferencesApi, "save").mockResolvedValue(data);
    show();
    await userEvent.click(await screen.findByRole("checkbox", { name: "Newsletter" }));
    await userEvent.click(screen.getByRole("button", { name: "Save my choice" }));
    expect(save).toHaveBeenCalledWith("t", false, ["news", "promo"]);
    expect(screen.queryByRole("checkbox", { name: /Security/ })).toBeNull();
  });
});

describe("marketing helpers", () => {
  it("hides the page without the flag", () => {
    expect(passesNavFlagGate("/marketing", { marketingEnabled: false } as AuthUser)).toBe(false);
    expect(passesNavFlagGate("/marketing", { marketingEnabled: true } as AuthUser)).toBe(true);
  });
  it("describes segment rules in words", () => {
    const tags = [{ id: "a", name: "firewall" }, { id: "b", name: "school" }];
    expect(describeRules({ anyTagIds: ["a"], allTagIds: [], noneTagIds: ["b"] }, tags)).toBe("at least one of firewall · none of school");
  });
  it("sends only the filters that are set", () => {
    expect(addressQuery({ q: " x ", tagId: null, segmentId: "s", status: "all", page: 2 })).toBe("page=2&status=all&q=x&segmentId=s");
  });
});
