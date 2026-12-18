import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { mailingInput, type Mailing } from "@/lib/marketing-mailings-api";
import { TestFields } from "./TestFields";

const draft = {
  name: "News", templateId: "t1", audience: "Everyone", segmentId: null, trackOpens: null, trackClicks: null,
  testKind: null, testSubject: "", testTemplateId: null, testPercent: 20, testHours: 24, testBy: "Clicks",
} as unknown as Mailing;
const tested = { ...draft, testKind: "Subject", testSubject: "B", testPercent: 30 } as Mailing;

describe("A/B test of a draft", () => {
  it("starts with the subject and can be switched off", async () => {
    const onChange = vi.fn();
    const { rerender } = render(<TestFields mailing={draft} templates={[]} disabled={false} onChange={onChange} />);
    await userEvent.click(screen.getByRole("checkbox"));
    expect(onChange).toHaveBeenLastCalledWith({ kind: "Subject", subject: "", templateId: null, percent: 20, waitHours: 24, winnerBy: "Clicks" });
    rerender(<TestFields mailing={tested} templates={[]} disabled={false} onChange={onChange} />);
    await userEvent.click(screen.getByRole("checkbox"));
    expect(onChange).toHaveBeenLastCalledWith(null);
  });

  it("saves the second subject once, on leaving the field", async () => {
    const onChange = vi.fn();
    render(<TestFields mailing={tested} templates={[]} disabled={false} onChange={onChange} />);
    const field = screen.getByLabelText("Subject of version B");
    await userEvent.type(field, "etter");
    expect(onChange).not.toHaveBeenCalled();
    await userEvent.tab();
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onChange.mock.calls[0][0]).toMatchObject({ subject: "Better", percent: 30 });
  });

  it("asks nothing about a winner when everyone is in the test", () => {
    render(<TestFields mailing={{ ...tested, testPercent: 100 }} templates={[]} disabled={false} onChange={vi.fn()} />);
    expect(screen.queryByLabelText("The winner has the most")).toBeNull();
    expect(screen.queryByLabelText("Decide after")).toBeNull();
  });

  it("keeps the test when another choice of the draft changes", () => {
    expect(mailingInput(tested).test).toMatchObject({ kind: "Subject", subject: "B", percent: 30 });
    expect(mailingInput(draft).test).toBeNull();
  });
});
