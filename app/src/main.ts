import { createApp } from "vue";
import PetApp from "./pet/PetApp.vue";
import MainApp from "./main/MainApp.vue";
import "./style.css";

const isMain = location.hash.startsWith("#/main");
createApp(isMain ? MainApp : PetApp).mount("#app");
