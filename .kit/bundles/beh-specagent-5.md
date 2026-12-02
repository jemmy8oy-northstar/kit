# In a new project's first analysis, the spec agent researches the market and what competitors already do
Work-item: beh-specagent-5
Flag: The spend cap counts replies only, but the card says web search costs per query, so the cents-a-reply estimate and the "at most about a dollar a day" ceiling do not bound search spend; he should set or confirm a search cap (level: high)
Review: escalated — the flag holds: the 100-replies cap limits model tokens but not web searches, which are billed per search, so one research run can cost well over the cents-a-reply estimate and comes out of his $10 with no top-up; spending money is his call, so he must set the search cap. Silence: build with at most 5 searches per research run, run research only when the project starts or when he asks, count each run as one reply against KIT_TRIAGE_DAILY_LIMIT, and record that as an unreviewed contract
Cards:
- BEH-SPECAGENT-5
Notes:
- kit.notes.md#2026-11-03-1019
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-SPECAGENT-5. Its contracts:
- "Kit as part of initial analysis kit helps you with market research and assessing what the competitors do"
- my assumption: it is one step of the design conversation in BEH-SPECAGENT-1, not a page of its own: the agent names the closest existing products, what each does and charges, and where the user's idea differs, and writes that as a note on the project for the user to keep or discard
- my assumption: it needs web search, which costs per query on top of the model, so it runs once when the project starts and again only when asked
- my assumption on the spend cap he has not set: 100 replies a day per server (KIT_TRIAGE_DAILY_LIMIT changes it, 0 switches it off), each at most 1024 tokens out, with the card cached. My estimate, not a measurement: about a cent a reply on Haiku, so at most about a dollar a day
- "I have the kit Anthropic api $10 credit with no auto credit. Let's see how long this lasts for personal use" (kit.notes.md#2026-11-02-1212)
- my assumption: the daily cap stays at 100 replies, since his $10 with no top-up is the hard stop; when the credit runs out a reply fails, costs nothing from the allowance, and the chat says it could not answer
- my assumption: without the key the Inbox shows no chat at all, and a reply that fails costs nothing from the day's allowance

Test plan:
- BEH-SPECAGENT-5: a new project's first analysis runs the research once and writes one project note naming the closest existing products, what each does and charges, and where the user's idea differs
- BEH-SPECAGENT-5: opening the project again does not re-run the research; it runs again only when the user asks
- BEH-SPECAGENT-5: the research note is kept on the project as a note the user can keep or discard, and discarding it changes nothing else in the spec
- BEH-SPECAGENT-5: each reply is capped at 1024 output tokens and the card is sent cached
- BEH-SPECAGENT-5: the daily limit is 100 replies per server; the 101st reply in a day fails with the chat saying it could not answer, and costs nothing from the allowance
- BEH-SPECAGENT-5: KIT_TRIAGE_DAILY_LIMIT changes the daily limit, and 0 switches replies off
- BEH-SPECAGENT-5: a reply that fails because the API credit has run out costs nothing from the day's allowance and the chat says it could not answer
- BEH-SPECAGENT-5: without the Anthropic API key the Inbox shows no chat at all and no reply is attempted
