import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { mailTicketApi, type MailTicketPage } from "@/lib/marketing-api";
import { PublicMailTicketPage } from "./PublicMailTicketPage";

const data: MailTicketPage = { senderName: "Example BV", email: "a…@example.com", title: "Call me", note: "We call you.", ticketNumber: null };

function show(token: string) {
  render(
    <QueryClientProvider client={new QueryClient()}>
      <PublicMailTicketPage token={token} blockId="k" />
    </QueryClientProvider>,
  );
}

describe("ticket button page", () => {
  beforeEach(() => { vi.restoreAllMocks(); });

  it("asks for a ticket only after the confirmation", async () => {
    vi.spyOn(mailTicketApi, "get").mockResolvedValue(data);
    const request = vi.spyOn(mailTicketApi, "request").mockResolvedValue({ ...data, ticketNumber: 1234 });
    show("t");
    await userEvent.type(await screen.findByLabelText("Message (optional)"), "After noon ");
    expect(request).not.toHaveBeenCalled();
    await userEvent.click(screen.getByRole("button", { name: "Send my request" }));
    expect(request).toHaveBeenCalledWith("t", "k", "After noon");
    expect(await screen.findByText(/Its number is 1234/)).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Send my request" })).toBeNull();
  });

  it("asks the server nothing for a test mail", () => {
    const get = vi.spyOn(mailTicketApi, "get");
    show("test");
    expect(screen.getByRole("heading", { name: "This is a test mail" })).toBeTruthy();
    expect(get).not.toHaveBeenCalled();
  });
});
