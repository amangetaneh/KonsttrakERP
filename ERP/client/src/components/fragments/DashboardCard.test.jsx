import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import DashboardCard from "./DashboardCard";

// Match the CommonJS default wrapper observed by Chromium in the production bundle.
vi.mock("react-card-flip", async (importOriginal) => {
  const actual = await importOriginal();
  return { default: { default: actual.default.default ?? actual.default } };
});

it("renders the actual flip-card package and preserves its navigation after flipping", async () => {
  render(
    <MemoryRouter>
      <DashboardCard
        img="/synthetic-card.svg"
        title="Synthetic card"
        links={[{ to: "/site", label: "Synthetic sites" }]}
      />
    </MemoryRouter>,
  );
  await userEvent.click(screen.getByRole("img", { name: "Synthetic card" }));
  expect(screen.getByRole("link", { name: "Synthetic sites" })).toHaveAttribute(
    "href",
    "/site",
  );
});
