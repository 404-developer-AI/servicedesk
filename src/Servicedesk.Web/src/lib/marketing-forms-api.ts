import { request } from "@/lib/http";
import { MARKETING_KEY } from "@/lib/marketing-api";

/// Sign-up forms of Marketing, and their public pages. An address only joins
/// the list after the link in the confirmation mail (double opt-in).

/// Every text of a form: its page, the confirmation mail, and the page behind it.
export interface FormTexts {
  title: string;
  intro: string;
  emailLabel: string;
  firstNameLabel: string;
  lastNameLabel: string;
  companyLabel: string;
  consent: string;
  button: string;
  done: string;
  mailSubject: string;
  mailText: string;
  mailButton: string;
  mailReason: string;
  confirmTitle: string;
  confirmButton: string;
  confirmed: string;
}

export interface MarketingFormInput {
  name: string;
  categoryId: string | null;
  tagIds: string[];
  askName: boolean;
  askCompany: boolean;
  isActive: boolean;
  texts: FormTexts;
}

export interface MarketingForm extends MarketingFormInput {
  id: string;
  /// Signed up, but not confirmed yet.
  waiting: number;
  confirmed: number;
  updatedUtc: string;
}

export interface MarketingForms {
  items: MarketingForm[];
  baseUrl: string;
  /// Why no confirmation mail can be sent, so nobody can sign up.
  senderError: string | null;
}

/// What a new form starts with.
export const NEW_FORM_TEXTS: FormTexts = {
  title: "Subscribe to our newsletter",
  intro: "",
  emailLabel: "E-mail address",
  firstNameLabel: "First name",
  lastNameLabel: "Last name",
  companyLabel: "Company",
  consent: "We only use your address to send you this mail. You can unsubscribe at any time.",
  button: "Subscribe",
  done: "Almost done. We sent you a mail. Click the button in it to confirm your subscription.",
  mailSubject: "Confirm your subscription",
  mailText: "Click the button to confirm that you want to receive our mail.",
  mailButton: "Yes, subscribe me",
  mailReason: "You get this mail because someone entered this address on our website. Was it not you? Then you don't have to do anything.",
  confirmTitle: "Confirm your subscription",
  confirmButton: "Confirm",
  confirmed: "Thank you, you are subscribed.",
};

export const marketingFormKeys = { list: () => [...MARKETING_KEY, "forms"] as const };

const base = "/api/marketing/forms";
const enc = encodeURIComponent;

export const marketingFormsApi = {
  list: () => request<MarketingForms>("GET", base),
  save: (id: string | null, input: MarketingFormInput) =>
    request<{ id: string }>(id ? "PUT" : "POST", id ? `${base}/${enc(id)}` : base, input),
  remove: (id: string) => request<void>("DELETE", `${base}/${enc(id)}`),
};

// ---- public pages: no session ---------------------------------------------------

export interface PublicForm extends Pick<FormTexts, "title" | "intro" | "emailLabel" | "firstNameLabel" | "lastNameLabel" | "companyLabel" | "consent" | "button"> {
  senderName: string;
  askName: boolean;
  askCompany: boolean;
}

export interface SignupInput {
  email: string;
  firstName: string;
  lastName: string;
  companyName: string;
  /// Hidden from people; only robots fill it in.
  website: string;
}

export interface SignupConfirmation {
  senderName: string;
  email: string;
  confirmed: boolean;
  title: string;
  button: string;
  done: string;
}

const publicForm = (id: string) => `/api/marketing-forms/${enc(id)}`;
const signup = (token: string) => `/api/marketing-signups/${enc(token)}`;

export const subscribeApi = {
  form: (id: string) => request<PublicForm>("GET", publicForm(id), undefined, { credentials: "omit" }),
  signUp: (id: string, input: SignupInput) => request<{ done: string }>("POST", publicForm(id), input, { credentials: "omit" }),
  get: (token: string) => request<SignupConfirmation>("GET", signup(token), undefined, { credentials: "omit" }),
  confirm: (token: string) => request<SignupConfirmation>("POST", signup(token), undefined, { credentials: "omit" }),
};
