import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { ApiError } from "@/lib/http";
import { subscribeApi, type PublicForm, type SignupConfirmation } from "@/lib/marketing-forms-api";
import { PublicSubscribeConfirmPage, PublicSubscribePage } from "./PublicSubscribePage";

const form: PublicForm = {
  senderName: "Example BV", askName: false, askCompany: true, title: "Monthly news", intro: "Every month.", emailLabel: "Your e-mail",
  firstNameLabel: "Given name", lastNameLabel: "Family name", companyLabel: "Organisation", consent: "Leave whenever you want.", button: "Join",
};
const signup: SignupConfirmation = { senderName: "Example BV", email: "a…@example.com", confirmed: false, title: "One more step", button: "Yes", done: "You are in." };

function show(page: React.ReactElement) {
  render(<QueryClientProvider client={new QueryClient()}>{page}</QueryClientProvider>);
}

describe("sign-up form", () => {
  beforeEach(() => { vi.restoreAllMocks(); });

  it("asks only what the form asks, with its own texts", async () => {
    vi.spyOn(subscribeApi, "form").mockResolvedValue(form);
    const signUp = vi.spyOn(subscribeApi, "signUp").mockResolvedValue({ done: "Look in your mailbox." });
    show(<PublicSubscribePage formId="f" />);
    await userEvent.type(await screen.findByLabelText("Your e-mail"), "ann@example.com");
    await userEvent.type(screen.getByLabelText("Organisation"), "Example");
    expect(screen.queryByLabelText("Given name")).toBeNull();
    await userEvent.click(screen.getByRole("button", { name: "Join" }));
    expect(signUp).toHaveBeenCalledWith("f", { email: "ann@example.com", firstName: "", lastName: "", companyName: "Example", website: "" });
    expect(await screen.findByText("Look in your mailbox.")).toBeTruthy();
  });

  it("confirms only after the button", async () => {
    vi.spyOn(subscribeApi, "get").mockResolvedValue(signup);
    const confirm = vi.spyOn(subscribeApi, "confirm").mockResolvedValue({ ...signup, confirmed: true });
    show(<PublicSubscribeConfirmPage token="t" />);
    const button = await screen.findByRole("button", { name: "Yes" });
    expect(confirm).not.toHaveBeenCalled();
    await userEvent.click(button);
    expect(await screen.findByText("You are in.")).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Yes" })).toBeNull();
  });

  it("explains an expired link", async () => {
    vi.spyOn(subscribeApi, "get").mockRejectedValue(new ApiError(404, "/api/marketing-signups/t", "Not found"));
    show(<PublicSubscribeConfirmPage token="t" />);
    expect(await screen.findByRole("heading", { name: "This link does not work any more" })).toBeTruthy();
  });
});
