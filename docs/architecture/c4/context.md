# C4 · System context

```mermaid
flowchart TB
  customer(["Customer<br/>buys cakes and pastries"])
  operator(["Operator<br/>prepares orders, reviews deposits"])
  admin(["Administrator<br/>catalogue, prices, coupons, reports"])
  shopcart["ShopCart<br/>e-commerce platform for the bakery"]
  bank[["Bank<br/>receives deposits (outside the system)"]]

  customer -->|browses, orders, uploads proofs| shopcart
  operator -->|advances orders, approves or rejects deposits| shopcart
  admin -->|manages and reports| shopcart
  customer -->|deposits money| bank
  operator -->|checks the statement| bank
  shopcart -.->|card, only when switched on| provider[["Card provider<br/>hosted checkout"]]
```

The bank is not integrated: a human compares the proof with the bank statement. The card is off unless the deployment turns it on; the server never receives a card number.
